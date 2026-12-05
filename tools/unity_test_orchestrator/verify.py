"""Evidence verification: recompute the SHA-256 manifest and report drift."""
from __future__ import annotations

import json
import os
import pathlib

from .evidence import MANIFEST_NAME, sha256_file


class VerifyError(RuntimeError):
    pass


def verify_evidence(run_dir) -> dict:
    run_dir = pathlib.Path(run_dir)
    manifest_path = run_dir / MANIFEST_NAME
    if not manifest_path.is_file():
        raise VerifyError(f"missing {manifest_path}")
    try:
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    except json.JSONDecodeError as exc:
        raise VerifyError(f"corrupt manifest: {exc}")
    recorded = manifest.get("files", {})
    if not isinstance(recorded, dict):
        raise VerifyError("manifest 'files' is not an object")
    problems = []
    for rel, expected in sorted(recorded.items()):
        parts = pathlib.PurePosixPath(str(rel)).parts
        if (pathlib.PurePosixPath(str(rel)).is_absolute()
                or ".." in parts or not parts):
            problems.append(f"manifest path escapes run dir: {rel}")
            continue
        p = run_dir / rel
        if str(expected).startswith("symlink:"):
            if not p.is_symlink() or \
                    os.readlink(p) != str(expected)[len("symlink:"):]:
                problems.append(f"symlink mismatch {rel}")
            continue
        if p.is_symlink():
            problems.append(f"manifested path is a symlink: {rel}")
            continue
        if not p.is_file():
            problems.append(f"missing file {rel}")
            continue
        actual = sha256_file(p)
        if actual != expected:
            problems.append(f"hash mismatch {rel}")
    for p in sorted(run_dir.rglob("*")):
        rel = p.relative_to(run_dir).as_posix()
        if p.is_symlink():
            # Manifested symlinks were already target-verified in pass 1;
            # only unrecorded ones are a problem.
            if rel not in recorded:
                problems.append(f"unmanifested symlink {rel}")
            continue
        if not p.is_file():
            continue
        if rel == MANIFEST_NAME:
            continue
        if rel not in recorded:
            problems.append(f"unmanifested file {rel}")
    return {
        "runDir": str(run_dir),
        "fileCount": len(recorded),
        "problems": problems,
        "ok": not problems,
    }
