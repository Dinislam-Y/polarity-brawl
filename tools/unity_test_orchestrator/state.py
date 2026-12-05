"""Atomic run-state store driving the resume state machine."""
from __future__ import annotations

import json
import os
import pathlib
import tempfile

from .models import RunPhase


class StateError(RuntimeError):
    pass


class JsonStateStore:
    def __init__(self, path):
        self.path = pathlib.Path(path)
        self.data: dict = {
            "schemaVersion": 1,
            "runId": "",
            "phase": RunPhase.CREATED.value,
            "phaseHistory": [],
            "planPath": "",
            "planSha256": "",
            "unity": {},
            "revisions": {},
            "outputDir": "",
            "suites": {},
            "workspaces": {},
            "lockPath": "",
            "playerBuild": False,
            "createdUtc": "",
            "completedUtc": "",
        }

    def transition(self, phase: RunPhase, utc: str = "") -> None:
        self.data["phase"] = phase.value
        self.data["phaseHistory"].append({"phase": phase.value, "utc": utc})
        self.save()

    def save(self) -> None:
        self.path.parent.mkdir(parents=True, exist_ok=True)
        fd, tmp = tempfile.mkstemp(dir=str(self.path.parent),
                                   prefix=".state-", suffix=".tmp")
        try:
            with os.fdopen(fd, "w", encoding="utf-8") as fh:
                json.dump(self.data, fh, indent=2, sort_keys=True)
                fh.write("\n")
                fh.flush()
                os.fsync(fh.fileno())
            os.replace(tmp, self.path)
        except BaseException:
            try:
                os.unlink(tmp)
            except OSError:
                pass
            raise

    def load(self) -> dict:
        try:
            self.data = json.loads(self.path.read_text(encoding="utf-8"))
        except (OSError, json.JSONDecodeError) as exc:
            raise StateError(f"cannot load state {self.path}: {exc}")
        return self.data

    def suite(self, suite_id: str) -> dict:
        return self.data["suites"].setdefault(suite_id, {})

    @property
    def phase(self) -> RunPhase:
        return RunPhase(self.data["phase"])
