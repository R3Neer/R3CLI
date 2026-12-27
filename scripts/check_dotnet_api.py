"""Compare R3Cli's managed API with the baseline using the repository SDK."""

from __future__ import annotations

import argparse
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
from zipfile import ZipFile


ROOT = Path(__file__).resolve().parents[1]
BASELINE = "6abedf93ced644a8eb01323258f05b7149778372"
PROJECT = "src/R3Cli/R3Cli.csproj"
CONTRACT = "tests/R3Cli.ApiContract/R3Cli.ApiContract.csproj"


def build(dotnet: str, root: Path, artifacts: Path, manifest: Path) -> None:
    result = subprocess.run(
        [
            dotnet, "msbuild", PROJECT, "-nologo", "-restore", "-t:Build,ResolveReferences",
            "-p:Configuration=Release", f"-p:ArtifactsPath={artifacts}",
            "-getProperty:TargetPath", "-getItem:ReferencePath",
        ],
        cwd=root, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True,
    )
    if result.returncode:
        sys.stderr.write(result.stderr or result.stdout)
        result.check_returncode()
    sys.stderr.write(result.stderr)
    data = json.loads(result.stdout)
    assembly = data["Properties"]["TargetPath"]
    references = [item["FullPath"] for item in data["Items"]["ReferencePath"]]
    manifest.write_text("\n".join([assembly, *references]) + "\n", encoding="utf-8")


def check(dotnet: str) -> None:
    with tempfile.TemporaryDirectory(prefix="r3cli-api-") as temporary:
        work = Path(temporary)
        baseline = work / "baseline"
        archive = work / "baseline.zip"
        if subprocess.run(["git", "cat-file", "-e", f"{BASELINE}^{{commit}}"], cwd=ROOT).returncode:
            raise RuntimeError(f"API baseline {BASELINE} is missing. Fetch history containing that commit.")
        subprocess.run(
            ["git", "archive", "--format=zip", f"--output={archive}", BASELINE,
             "Directory.Build.props", "src/R3Cli", "docs/configuration/built-in-themes.json"],
            cwd=ROOT, check=True,
        )
        with ZipFile(archive) as source:
            source.extractall(baseline)
        shutil.copyfile(ROOT / "global.json", baseline / "global.json")

        before = work / "baseline.references"
        after = work / "current.references"
        print(f"Building API baseline {BASELINE} and current R3Cli.", flush=True)
        build(dotnet, baseline, work / "baseline-artifacts", before)
        build(dotnet, ROOT, work / "current-artifacts", after)
        subprocess.run(
            [dotnet, "run", "--project", CONTRACT, "-c", "Release", "--artifacts-path", str(work / "contract-artifacts"),
             "--", str(before), str(after)],
            cwd=ROOT, check=True,
        )


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet", help="Path to dotnet if it is not on PATH")
    args = parser.parse_args()
    try:
        check(args.dotnet)
    except (RuntimeError, subprocess.CalledProcessError) as error:
        sys.exit(str(error))


if __name__ == "__main__":
    main()
