"""Assemble local R3CLI presentation artifacts without publishing or installing them."""

from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile


ROOT = Path(__file__).resolve().parents[1]
BRIDGE = "src/R3Cli.Bridge/R3Cli.Bridge.csproj"
PLUGIN = "src/R3Cli.Nushell/R3Cli.Nushell.csproj"
LIBRARY = "src/R3Cli/R3Cli.csproj"


def run(*arguments: str) -> None:
    subprocess.run(arguments, cwd=ROOT, check=True)


def merge_runtime(source: Path, destination: Path) -> None:
    for source_file in sorted(source.rglob("*")):
        if not source_file.is_file():
            continue
        target = destination / source_file.relative_to(source)
        target.parent.mkdir(parents=True, exist_ok=True)
        if target.exists():
            if digest(source_file) != digest(target):
                raise RuntimeError(f"Different runtime files share {target.name}.")
            continue
        shutil.copy2(source_file, target)


def digest(path: Path) -> str:
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def stage(destination: Path, dotnet: str) -> None:
    if destination.exists() and (not destination.is_dir() or any(destination.iterdir())):
        raise ValueError(f"Choose a new or empty destination: {destination}")
    destination.mkdir(parents=True, exist_ok=True)

    sdk = subprocess.check_output((dotnet, "--version"), cwd=ROOT, text=True).strip()
    with tempfile.TemporaryDirectory(prefix="r3cli release build ") as temporary:
        root = Path(temporary)
        for project, name in ((BRIDGE, "bridge"), (PLUGIN, "plugin")):
            published = root / name
            run(dotnet, "publish", project, "--configuration", "Release", "--no-self-contained",
                "--output", str(published), "--nologo")
            merge_runtime(published, destination / "bin")

    run(dotnet, "pack", LIBRARY, "--configuration", "Release", "--output", str(destination / "dotnet"), "--nologo")
    run(sys.executable, "-m", "pip", "wheel", "--no-deps", "--wheel-dir", str(destination / "python"), str(ROOT))
    shutil.copytree(ROOT / "powershell" / "R3CLI.Presentation", destination / "powershell" / "R3CLI.Presentation")
    nushell = destination / "nushell" / "r3cli"
    nushell.mkdir(parents=True)
    shutil.copy2(ROOT / "nushell" / "r3cli" / "presentation.nu", nushell / "presentation.nu")
    shutil.copy2(ROOT / "LICENSE", destination / "LICENSE")
    shutil.copy2(ROOT / "docs" / "integration" / "local-artifacts.md", destination / "README.md")

    manifest = {
        "version": 1,
        "dotnet_sdk": sdk,
        "files": {
            path.relative_to(destination).as_posix(): digest(path)
            for path in sorted(destination.rglob("*")) if path.is_file()
        },
    }
    (destination / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(destination)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--destination", required=True, type=Path)
    parser.add_argument("--dotnet", default="dotnet", help="Path to dotnet if it is not on PATH")
    arguments = parser.parse_args()
    stage(arguments.destination.expanduser().resolve(), arguments.dotnet)


if __name__ == "__main__":
    main()
