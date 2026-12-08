"""Create reproducible local deliveries for the Dropcheck examples."""

import argparse
import json
from hashlib import sha256
from pathlib import Path


def entry(path, content):
    return {"path": path, "size": len(content), "sha256": sha256(content).hexdigest()}


def delivery(directory, files, *, omit=(), change=None):
    directory.mkdir()
    manifest = {
        "title": "Field report",
        "version": "1.2.0",
        "createdAt": "2026-12-08T14:30:00+01:00",
        "deliveryDate": "2026-12-10",
        "cutoff": "17:30:00",
        "files": [entry(path, content) for path, content in files.items()],
    }
    for path, contents in files.items():
        if path not in omit:
            output = directory / path
            output.parent.mkdir(parents=True, exist_ok=True)
            output.write_bytes((change or {}).get(path, contents))
    (directory / "manifest.json").write_text(
        json.dumps(manifest, indent=2, ensure_ascii=False) + "\n", encoding="utf-8"
    )
    return manifest


def make_fixtures(root):
    root.mkdir()
    files = {
        "report.txt": b"R" * 2048,
        "maps/overview.txt": b"map data\n",
        "maps/café notes.txt": "Accès au site\n".encode(),
    }
    valid = delivery(root / "valid", files)
    issues = delivery(
        root / "issues",
        files,
        omit=("maps/café notes.txt",),
        change={"report.txt": b"R" * 1024, "maps/overview.txt": b"MAP DATA\n"},
    )
    paced = delivery(
        root / "paced",
        {f"images/image {n:02}.bin": bytes([n]) * 65536 for n in range(10)},
    )
    invalid = root / "invalid.json"
    invalid.write_text(
        json.dumps(
            {**valid, "files": [{**valid["files"][0], "path": "../report.txt"}]}
        ),
        encoding="utf-8",
    )
    return valid, issues, paced


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "directory", type=Path, help="New directory for fixture deliveries"
    )
    make_fixtures(parser.parse_args().directory)
