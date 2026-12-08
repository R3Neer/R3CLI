"""Verify the assembled R3CLI bundle from an isolated, offline installation."""

import argparse
import json
import os
import shutil
import subprocess
import sys
import xml.etree.ElementTree as ET
from contextlib import contextmanager
from hashlib import sha256
from pathlib import Path
from tempfile import TemporaryDirectory
from time import monotonic, sleep
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
SUITES = (
    "test_presentation_vertical_slice.py",
    "test_presentation_adapters.py",
    "test_nushell_presentation_adapter.py",
)


def run(command, cwd, environment):
    subprocess.run(
        [str(argument) for argument in command],
        cwd=cwd,
        env=environment,
        stdin=subprocess.DEVNULL,
        timeout=120,
        check=True,
    )


@contextmanager
def temporary_installation():
    temporary = TemporaryDirectory(prefix="r3cli stage ")
    try:
        yield Path(temporary.name)
    finally:
        deadline = monotonic() + 8
        while True:
            try:
                temporary.cleanup()
                break
            except OSError as error:
                if getattr(error, "winerror", None) not in (5, 32, 145) or monotonic() >= deadline:
                    raise
                sleep(0.20)


def verify_manifest(bundle):
    manifest = json.loads((bundle / "manifest.json").read_text(encoding="utf-8"))
    actual = {
        file.relative_to(bundle).as_posix(): sha256(file.read_bytes()).hexdigest()
        for file in bundle.rglob("*")
        if file.is_file() and file != bundle / "manifest.json"
    }
    if manifest["version"] != 1 or manifest["files"] != actual:
        raise ValueError("Bundle files do not match the SHA-256 manifest")
    print(f"Verified the SHA-256 manifest for {len(actual)} files", flush=True)


def read_package_identity(package):
    with ZipFile(package) as archive:
        manifest = next(name for name in archive.namelist() if name.endswith(".nuspec"))
        metadata = ET.fromstring(archive.read(manifest))
    return metadata.findtext(".//{*}id"), metadata.findtext(".//{*}version")


def prepare_fixtures(installation):
    tests = installation / "tests"
    tests.mkdir()
    for name in SUITES:
        shutil.copy2(ROOT / "tests" / name, tests / name)
    shutil.copytree(ROOT / "tests" / "presentation_acceptance", tests / "presentation_acceptance",
                    ignore=shutil.ignore_patterns("__pycache__"))
    shutil.copytree(ROOT / "docs" / "schemas", installation / "docs" / "schemas")
    for setting in ("global.json", "Directory.Build.props"):
        shutil.copy2(ROOT / setting, installation / setting)


def verify_csharp(installation, dotnet, nuget_source, environment):
    print("\nC# NuGet package", flush=True)
    package_directory = installation / "dotnet"
    package, = package_directory.glob("R3Cli.*.nupkg")
    package_id, package_version = read_package_identity(package)
    if package_id != "R3Cli" or not package_version:
        raise ValueError(f"Unexpected NuGet package metadata in {package.name}")

    fixture = ROOT / "tests" / "R3Cli.SessionContract"
    consumer = installation / "CSharp consumer"
    consumer.mkdir()
    for source in fixture.glob("*.cs"):
        shutil.copy2(source, consumer / source.name)

    original_project = ET.parse(fixture / "R3Cli.SessionContract.csproj")
    reference = original_project.getroot().find("./ItemGroup/ProjectReference")
    if reference is None:
        raise ValueError("The session contract fixture must declare a ProjectReference")
    reference.tag = "PackageReference"
    reference.attrib = {"Include": package_id, "Version": package_version}
    project = consumer / "R3Cli.SessionContract.csproj"
    original_project.write(project, encoding="utf-8", xml_declaration=True)

    run(
        [dotnet, "restore", project, "--disable-build-servers", "--source", package_directory,
         "--source", nuget_source, "-p:NuGetAudit=false"],
        consumer, environment,
    )
    run(
        [dotnet, "build", project, "-c", "Release", "--no-restore", "--nologo",
         "--disable-build-servers", "-p:UseSharedCompilation=false"],
        consumer, environment,
    )
    run(
        [dotnet, consumer / "bin" / "Release" / "net11.0" / "R3Cli.SessionContract.dll"],
        consumer, environment,
    )


def install_python(installation, wheelhouse, clean_host):
    print("\nPython wheel installed offline", flush=True)
    wheel, = (installation / "python").glob("r3_cli-*.whl")
    target = installation / "src"
    run(
        [sys.executable, "-B", "-m", "pip", "--isolated", "--disable-pip-version-check",
         "--no-cache-dir", "install", "--no-index", "--find-links", wheelhouse,
         "--target", target, wheel],
        installation, clean_host,
    )
    isolated = {**clean_host, "PYTHONNOUSERSITE": "1", "PYTHONPATH": str(target)}
    run(
        [sys.executable, "-B", "-c",
         "import pathlib,sys,r3_cli,r3_cli.presentation;"
         "root=pathlib.Path(sys.argv[1]).resolve();"
         "assert pathlib.Path(r3_cli.__file__).resolve().is_relative_to(root);"
         "assert pathlib.Path(r3_cli.presentation.__file__).resolve().is_relative_to(root)",
         target],
        installation, isolated,
    )
    return isolated


def verify_bridge(installation, bridge, dotnet, environment):
    print("\nRelease bridge report", flush=True)
    fixture = installation / "tests" / "test_presentation_vertical_slice.py"
    command = [sys.executable, "-B", fixture, "--bridge", bridge, "--dotnet", dotnet]
    run([*command, "-k", "report", "-v"], installation, environment)
    run([*command, "-k", "presentation_json", "-v"], installation, environment)


def verify_adapters(installation, bridge, plugin, arguments, environment):
    print("\nInstalled Python and PowerShell adapters", flush=True)
    run(
        [sys.executable, "-B", installation / "tests" / "test_presentation_adapters.py",
         "--bridge", bridge, "--dotnet", arguments.dotnet, "--pwsh", arguments.pwsh, "-v"],
        installation, environment,
    )
    print("\nPackaged Nushell module and plugin", flush=True)
    run(
        [sys.executable, "-B", installation / "tests" / "test_nushell_presentation_adapter.py",
         "--bridge", bridge, "--plugin", plugin, "--nu", arguments.nu,
         "--dotnet", arguments.dotnet, "-v"],
        installation, environment,
    )


def tool(parser, name, executable):
    if not executable:
        parser.error(f"--{name} is required")
    found = shutil.which(executable)
    if not found:
        parser.error(f"Cannot find {name} executable: {executable}")
    return Path(found).resolve()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("bundle", type=Path)
    parser.add_argument("--wheelhouse", type=Path, required=True, help="Local Python dependency wheels")
    parser.add_argument("--nuget-source", type=Path, required=True, help="Local NuGet dependency feed or cache")
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--pwsh", default="pwsh")
    parser.add_argument("--nu", default="nu")
    arguments = parser.parse_args()
    for name in ("dotnet", "pwsh", "nu"):
        setattr(arguments, name, tool(parser, name, str(getattr(arguments, name))))
    bundle = arguments.bundle.resolve(strict=True)
    wheelhouse = arguments.wheelhouse.resolve(strict=True)
    nuget_source = arguments.nuget_source.resolve(strict=True)
    verify_manifest(bundle)

    with temporary_installation() as temporary:
        installation = temporary / "Installed bundle"
        shutil.copytree(bundle, installation)
        verify_manifest(installation)
        prepare_fixtures(installation)

        clean_host = dict(os.environ)
        for setting in ("PYTHONPATH", "PYTHONHOME", "R3CLI_BRIDGE", "R3CLI_CONFIG", "R3CLI_NU_PLUGIN"):
            clean_host.pop(setting, None)
        clean_host.update(
            DOTNET_CLI_HOME=str(temporary / "dotnet home"),
            DOTNET_CLI_TELEMETRY_OPTOUT="1",
            DOTNET_ADD_GLOBAL_TOOLS_TO_PATH="0",
            DOTNET_GENERATE_ASPNET_CERTIFICATE="0",
            MSBUILDDISABLENODEREUSE="1",
            DOTNET_NOLOGO="1",
            NUGET_PACKAGES=str(temporary / "restored packages"),
        )
        verify_csharp(installation, arguments.dotnet, nuget_source, clean_host)

        environment = install_python(installation, wheelhouse, clean_host)
        binary = installation / "bin"
        bridge = binary / "R3Cli.Bridge.dll"
        plugin = binary / ("nu_plugin_r3cli.exe" if os.name == "nt" else "nu_plugin_r3cli")
        verify_bridge(installation, bridge, arguments.dotnet, environment)
        verify_adapters(installation, bridge, plugin, arguments, environment)

    print("\nAll offline bundle checks passed.", flush=True)


if __name__ == "__main__":
    main()
