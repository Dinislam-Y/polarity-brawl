#!/usr/bin/env python3
"""Reproducible top-level builder for the Blender vertical slice.

This script is intentionally executable with the system Python.  Zone scripts
are still run by the installed Blender binary through their guarded shell
runners, so every Python exception becomes a non-zero production build.
"""

from __future__ import annotations

import argparse
import subprocess
import sys
from pathlib import Path


PROJECT_ROOT = Path(__file__).resolve().parents[2]
STAGES = {
    "master": PROJECT_ROOT / "tools" / "blender" / "run_master_scene.sh",
    "core": PROJECT_ROOT / "tools" / "blender" / "run_core_zone.sh",
    "environment": PROJECT_ROOT / "tools" / "blender" / "run_environment_zone.sh",
}


def run(command: list[str]) -> None:
    subprocess.run(command, cwd=PROJECT_ROOT, check=True)


def run_stage(stage: str) -> None:
    runner = STAGES[stage]
    if not runner.is_file():
        raise FileNotFoundError(f"Production runner is missing: {runner.relative_to(PROJECT_ROOT)}")
    run(["/bin/sh", str(runner)])


def main() -> None:
    parser = argparse.ArgumentParser(description="Build POLAR SALVAGE FOUNDRY vertical-slice assets")
    parser.add_argument(
        "--stage",
        choices=("all", "master", "core", "environment", "finalize"),
        default="all",
    )
    args = parser.parse_args()
    if args.stage == "all":
        for stage in ("master", "core", "environment"):
            run_stage(stage)
    elif args.stage != "finalize":
        run_stage(args.stage)
    if args.stage in {"all", "finalize"}:
        run(["node", "tools/blender/finalize_vertical_slice_manifests.mjs"])
        run(["node", "tools/validate-blender-vertical-slice.mjs", "--require-staged"])


if __name__ == "__main__":
    try:
        main()
    except (FileNotFoundError, subprocess.CalledProcessError) as error:
        print(f"POLAR SALVAGE build failed: {error}", file=sys.stderr)
        raise SystemExit(1) from error

