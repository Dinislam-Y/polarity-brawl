"""Evidence package writer and SHA-256 manifest."""
from __future__ import annotations

import hashlib
import json
import os
import pathlib
import tempfile

MANIFEST_NAME = "sha256-manifest.json"


def sha256_file(path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as fh:
        for chunk in iter(lambda: fh.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def write_json(path, obj) -> None:
    """Deterministic atomic JSON write (sorted keys, newline-terminated)."""
    path = pathlib.Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    fd, tmp = tempfile.mkstemp(dir=str(path.parent), prefix=".evi-",
                               suffix=".tmp")
    try:
        with os.fdopen(fd, "w", encoding="utf-8") as fh:
            json.dump(obj, fh, indent=2, sort_keys=True)
            fh.write("\n")
            fh.flush()
            os.fsync(fh.fileno())
        os.replace(tmp, path)
    except BaseException:
        try:
            os.unlink(tmp)
        except OSError:
            pass
        raise


def write_manifest(run_dir) -> dict:
    """Hash every file under run_dir except the manifest itself.

    Symlinks are recorded as ``symlink:<target>`` so a directory swap can
    never evade the manifest.
    """
    run_dir = pathlib.Path(run_dir)
    files = {}
    for p in sorted(run_dir.rglob("*")):
        rel = p.relative_to(run_dir).as_posix()
        if rel == MANIFEST_NAME:
            continue
        if p.is_symlink():
            files[rel] = f"symlink:{os.readlink(p)}"
            continue
        if not p.is_file():
            continue
        files[rel] = sha256_file(p)
    manifest = {
        "schemaVersion": 1,
        "algorithm": "sha256",
        "files": files,
    }
    write_json(run_dir / MANIFEST_NAME, manifest)
    return manifest
