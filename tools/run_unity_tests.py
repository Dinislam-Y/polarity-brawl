#!/usr/bin/env python3
"""Convenience wrapper for ``python3 -m tools.unity_test_orchestrator``.

Adds the repository root to ``sys.path`` and delegates to the package CLI.
"""
import pathlib
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))

from tools.unity_test_orchestrator.cli import main

if __name__ == "__main__":
    raise SystemExit(main())
