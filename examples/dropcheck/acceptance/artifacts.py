"""Prepare reusable local artifacts for the Dropcheck launcher."""

from __future__ import annotations

from collections.abc import Callable
from contextlib import contextmanager
import errno
import hashlib
import importlib.util
import os
from pathlib import Path
import platform
import subprocess
import sys
from tempfile import TemporaryDirectory
import time


ROOT = Path(__file__).resolve().parents[3]
_BUNDLE_FILES = (
    "global.json", "Directory.Build.props", "Directory.Build.targets",
    "Directory.Packages.props", "NuGet.Config", "pyproject.toml", "README.md", "LICENSE",
    "scripts/stage_presentation.py", "docs/configuration/built-in-themes.json",
    "docs/integration/local-artifacts.md",
)
_SOURCE_DIRS = ("src", "powershell/R3CLI.Presentation", "nushell/r3cli", "examples/dropcheck/csharp")
_IGNORED = {"bin", "obj", "__pycache__", "build", "dist", ".venv", ".pytest_cache"}
_NUGET = "https://api.nuget.org/v3/index.json"


def bundle_key(sdk: str) -> str:
    """Fingerprint the actual checkout, including changes outside Git's index."""
    digest = hashlib.sha256()
    digest.update(f"dropcheck-v1\0{sdk}\0{platform.system()}\0{platform.machine()}".encode())
    paths = [ROOT / file for file in _BUNDLE_FILES if (ROOT / file).is_file()]
    for source in _SOURCE_DIRS:
        for directory, subdirs, files in os.walk(ROOT / source):
            subdirs[:] = [name for name in subdirs if name not in _IGNORED and not name.endswith(".egg-info")]
            paths.extend(Path(directory) / name for name in files if not name.endswith((".pyc", ".pyo")))
    for path in sorted(paths):
        relative = path.relative_to(ROOT).as_posix()
        digest.update(relative.encode("utf-8") + b"\0")
        with path.open("rb") as stream:
            digest.update(hashlib.file_digest(stream, "sha256").digest())
    return digest.hexdigest()[:20]


def python_key() -> str:
    return f"{sys.implementation.cache_tag}-{platform.system()}-{platform.machine()}"


class ArtifactCache:
    def __init__(self) -> None:
        self.directory = (ROOT / "dist" / "dropcheck-cache").resolve()
        if not self.directory.is_relative_to(ROOT):
            raise ValueError("The Dropcheck cache must stay within the repository.")
        self.directory.mkdir(parents=True, exist_ok=True)

    def prepare(self, name: str, label: str, build: Callable[[Path], None]) -> Path:
        destination = (self.directory / name).resolve()
        if destination.parent != self.directory:
            raise ValueError("An artifact must stay within the Dropcheck cache.")
        if destination.is_dir():
            print(f"Using cached {label}.", flush=True)
            return destination
        with _build_lock(self.directory / "prepare.lock"):
            if destination.is_dir():
                print(f"Using cached {label}.", flush=True)
                return destination
            print(f"Preparing {label} in {destination} ...", flush=True)
            with TemporaryDirectory(prefix="prepare-", dir=self.directory) as temporary:
                staging = Path(temporary).resolve() / "data"
                if not staging.is_relative_to(self.directory):
                    raise ValueError("The staging directory must stay within the Dropcheck cache.")
                build(staging)
                staging.rename(destination)
        return destination

    def bundle(self, dotnet: str) -> tuple[Path, str]:
        sdk = subprocess.check_output([dotnet, "--version"], cwd=ROOT, text=True, timeout=30).strip()
        key = bundle_key(sdk)

        def build(destination):
            subprocess.run(
                [sys.executable, "-B", str(ROOT / "scripts/stage_presentation.py"),
                 "--destination", str(destination), "--dotnet", dotnet],
                cwd=ROOT, check=True, timeout=300,
            )
            if bundle_key(sdk) != key:
                raise RuntimeError("Bundle inputs changed during the build. Run Dropcheck again.")

        return self.prepare(f"bundle-{key}", "presentation bundle", build), key

    def wheelhouse(self, bundle: Path) -> Path:
        (wheel,) = (bundle / "python").glob("r3_cli-*.whl")
        with wheel.open("rb") as stream:
            key = hashlib.file_digest(stream, "sha256").hexdigest()[:20]
        return self.prepare(
            f"wheels-{python_key()}-{key}", "Python runtime wheels",
            lambda target: pip("download", "--dest", str(target), str(wheel)),
        )

    def test_dependencies(self, terminal: bool) -> None:
        packages = {"jsonschema": "jsonschema>=4,<5"}
        if terminal:
            packages["winpty"] = "pywinpty>=2,<4"
            packages["pyte"] = "pyte>=0.8,<0.9"
        missing = [requirement for module, requirement in packages.items()
                   if importlib.util.find_spec(module) is None]
        if missing:
            key = hashlib.sha256("\0".join(missing).encode()).hexdigest()[:12]
            target = self.prepare(
                f"test-{python_key()}-{key}", "Python test dependencies",
                lambda destination: pip("install", "--target", str(destination), *missing),
            )
            sys.path.insert(0, str(target))


def pip(operation: str, *arguments: str) -> None:
    subprocess.run(
        [sys.executable, "-B", "-m", "pip", "--disable-pip-version-check", operation, *arguments],
        cwd=ROOT, check=True, timeout=180,
    )


def nuget_source(path: Path | None) -> str:
    return str(path.resolve(strict=True)) if path is not None else _NUGET


@contextmanager
def _build_lock(path: Path):
    # The OS releases the lock even if a preparing process is interrupted.
    with path.open("a+b") as lock:
        if os.name == "nt":
            import msvcrt

            def acquire():
                lock.seek(0)
                msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)

            def release():
                lock.seek(0)
                msvcrt.locking(lock.fileno(), msvcrt.LK_UNLCK, 1)
        else:
            import fcntl

            def acquire():
                fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)

            def release():
                fcntl.flock(lock, fcntl.LOCK_UN)

        deadline = time.monotonic() + 300
        while True:
            try:
                acquire()
                break
            except OSError as error:
                if error.errno not in (errno.EACCES, errno.EAGAIN):
                    raise
                if time.monotonic() >= deadline:
                    raise TimeoutError("Timed out waiting for another Dropcheck build.") from error
                time.sleep(0.1)
        try:
            yield
        finally:
            release()
