"""Pure domain models for the Unity test orchestrator.

No I/O happens here; every object is serializable to plain JSON-compatible
dictionaries via ``to_dict()``.
"""
from __future__ import annotations

import enum
from dataclasses import dataclass, field
from typing import Any


class Platform(enum.Enum):
    EDIT_MODE = "EditMode"
    PLAY_MODE = "PlayMode"


class RunPhase(enum.Enum):
    CREATED = "CREATED"
    VALIDATED = "VALIDATED"
    LOCKED = "LOCKED"
    WORKSPACE_READY = "WORKSPACE_READY"
    COMPILING = "COMPILING"
    COMPILED = "COMPILED"
    RUNNING_SUITE = "RUNNING_SUITE"
    SUITE_FINISHED = "SUITE_FINISHED"
    DIFFERENTIAL_READY = "DIFFERENTIAL_READY"
    EVIDENCE_FINALIZED = "EVIDENCE_FINALIZED"
    CLEANUP_READY = "CLEANUP_READY"
    COMPLETED = "COMPLETED"
    FAILED = "FAILED"
    CANCELLED = "CANCELLED"


TERMINAL_PHASES = frozenset({RunPhase.COMPLETED, RunPhase.FAILED, RunPhase.CANCELLED})


class RunStatus(enum.Enum):
    PASS = "PASS"
    TEST_FAILURE = "TEST_FAILURE"
    COMPILE_FAILURE = "COMPILE_FAILURE"
    UNITY_CRASH = "UNITY_CRASH"
    TIMEOUT = "TIMEOUT"
    SILENCE_TIMEOUT = "SILENCE_TIMEOUT"
    NO_XML = "NO_XML"
    ZERO_TESTS = "ZERO_TESTS"
    STALE_XML = "STALE_XML"
    MALFORMED_XML = "MALFORMED_XML"
    PROCESS_LOST = "PROCESS_LOST"
    INFRA_ERROR = "INFRA_ERROR"
    CANCELLED = "CANCELLED"
    LOCK_CONFLICT = "LOCK_CONFLICT"


class DiffClass(enum.Enum):
    CANDIDATE_NEW_FAILURE = "CANDIDATE_NEW_FAILURE"
    CANDIDATE_FIXED = "CANDIDATE_FIXED"
    PERSISTENT_FAILURE = "PERSISTENT_FAILURE"
    CHANGED_FAILURE = "CHANGED_FAILURE"
    MISSING_IN_CANDIDATE = "MISSING_IN_CANDIDATE"
    NEW_IN_CANDIDATE = "NEW_IN_CANDIDATE"
    NEW_WARNING = "NEW_WARNING"
    REMOVED_WARNING = "REMOVED_WARNING"
    DURATION_REGRESSION = "DURATION_REGRESSION"
    INFRA_MISMATCH = "INFRA_MISMATCH"


class TerminationReason(enum.Enum):
    NONE = "NONE"
    EXITED = "EXITED"
    WALL_TIMEOUT = "WALL_TIMEOUT"
    SILENCE_TIMEOUT = "SILENCE_TIMEOUT"
    CANCELLED = "CANCELLED"
    PROCESS_LOST = "PROCESS_LOST"


@dataclass(frozen=True)
class TestSuiteSpec:
    suite_id: str
    platform: Platform
    test_filter: str
    graphics: bool
    timeout_seconds: float
    silence_timeout_seconds: float
    minimum_test_count: int
    required: bool
    process_isolation: str = "suite"
    allowed_warnings: tuple = ()
    max_retries: int = 0
    duration_regression_factor: float = 2.0

    def to_dict(self) -> dict:
        return {
            "id": self.suite_id,
            "platform": self.platform.value,
            "filter": self.test_filter,
            "graphics": self.graphics,
            "timeoutSeconds": self.timeout_seconds,
            "silenceTimeoutSeconds": self.silence_timeout_seconds,
            "minimumTestCount": self.minimum_test_count,
            "required": self.required,
            "processIsolation": self.process_isolation,
            "allowedWarnings": list(self.allowed_warnings),
            "maxRetries": self.max_retries,
            "durationRegressionFactor": self.duration_regression_factor,
        }


@dataclass(frozen=True)
class TestPlan:
    schema_version: int
    project: str
    version_from_project: bool
    unity_version: str
    suites: tuple
    plan_sha256: str = ""

    def to_dict(self) -> dict:
        return {
            "schemaVersion": self.schema_version,
            "project": self.project,
            "unity": {
                "versionFromProject": self.version_from_project,
                **({"version": self.unity_version} if self.unity_version else {}),
            },
            "suites": [s.to_dict() for s in self.suites],
        }


@dataclass(frozen=True)
class RevisionSpec:
    name: str
    sha: str

    def to_dict(self) -> dict:
        return {"name": self.name, "sha": self.sha}


@dataclass
class TestCaseResult:
    fullname: str
    result: str
    duration: float = 0.0
    label: str = ""
    site: str = ""
    seed: int = 0
    failure_message: str = ""
    stack_trace: str = ""
    output: str = ""
    properties: dict = field(default_factory=dict)

    @property
    def failed(self) -> bool:
        return self.result == "Failed"

    @property
    def passed(self) -> bool:
        return self.result == "Passed"

    @classmethod
    def from_dict(cls, d: dict) -> "TestCaseResult":
        return cls(
            fullname=d.get("fullname", ""), result=d.get("result", ""),
            duration=d.get("duration", 0.0), label=d.get("label", ""),
            site=d.get("site", ""), seed=d.get("seed", 0),
            failure_message=d.get("failureMessage", ""),
            stack_trace=d.get("stackTrace", ""),
            output=d.get("output", ""),
            properties=dict(d.get("properties", {})))

    def to_dict(self) -> dict:
        return {
            "fullname": self.fullname,
            "result": self.result,
            "duration": self.duration,
            "label": self.label,
            "site": self.site,
            "seed": self.seed,
            "failureMessage": self.failure_message,
            "stackTrace": self.stack_trace,
            "output": self.output,
            "properties": dict(self.properties),
        }


@dataclass(frozen=True)
class WarningFingerprint:
    category: str
    fingerprint: str
    count: int = 1
    sample: str = ""

    @classmethod
    def from_dict(cls, d: dict) -> "WarningFingerprint":
        return cls(category=d.get("category", ""),
                   fingerprint=d.get("fingerprint", ""),
                   count=d.get("count", 1), sample=d.get("sample", ""))

    def to_dict(self) -> dict:
        return {
            "category": self.category,
            "fingerprint": self.fingerprint,
            "count": self.count,
            "sample": self.sample,
        }


@dataclass
class SuiteResult:
    suite_id: str
    revision: str
    status: RunStatus
    detail: str = ""
    total: int = 0
    passed: int = 0
    failed: int = 0
    skipped: int = 0
    inconclusive: int = 0
    test_cases: list = field(default_factory=list)
    duplicate_names: list = field(default_factory=list)
    warnings: list = field(default_factory=list)
    exit_code: Any = None
    wall_seconds: float = 0.0
    attempts: list = field(default_factory=list)
    retried: bool = False
    xml_path: str = ""
    log_path: str = ""
    graphics: bool = False
    platform: str = ""

    def to_dict(self) -> dict:
        return {
            "suiteId": self.suite_id,
            "revision": self.revision,
            "status": self.status.value,
            "detail": self.detail,
            "totals": {
                "total": self.total,
                "passed": self.passed,
                "failed": self.failed,
                "skipped": self.skipped,
                "inconclusive": self.inconclusive,
            },
            "testCases": [c.to_dict() for c in self.test_cases],
            "duplicateNames": list(self.duplicate_names),
            "warnings": [w.to_dict() for w in self.warnings],
            "exitCode": self.exit_code,
            "wallSeconds": self.wall_seconds,
            "attempts": list(self.attempts),
            "retried": self.retried,
            "xmlPath": self.xml_path,
            "logPath": self.log_path,
            "graphics": self.graphics,
            "platform": self.platform,
        }

    @classmethod
    def from_dict(cls, d: dict) -> "SuiteResult":
        """Reconstruct a completed suite's result for a resumed run —
        evidence stays on disk; only the in-memory view is rebuilt."""
        t = d.get("totals", {})
        r = cls(suite_id=d.get("suiteId", ""),
                revision=d.get("revision", ""),
                status=RunStatus(d.get("status", "INFRA_ERROR")),
                detail=d.get("detail", ""),
                total=t.get("total", 0), passed=t.get("passed", 0),
                failed=t.get("failed", 0), skipped=t.get("skipped", 0),
                inconclusive=t.get("inconclusive", 0),
                test_cases=[TestCaseResult.from_dict(c)
                            for c in d.get("testCases", [])],
                duplicate_names=list(d.get("duplicateNames", [])),
                warnings=[WarningFingerprint.from_dict(w)
                          for w in d.get("warnings", [])],
                exit_code=d.get("exitCode"),
                wall_seconds=d.get("wallSeconds", 0.0),
                attempts=list(d.get("attempts", [])),
                retried=d.get("retried", False),
                xml_path=d.get("xmlPath", ""), log_path=d.get("logPath", ""),
                graphics=d.get("graphics", False),
                platform=d.get("platform", ""))
        return r


@dataclass
class DiffEntry:
    classification: DiffClass
    suite_id: str
    subject: str
    detail: str = ""

    def to_dict(self) -> dict:
        return {
            "classification": self.classification.value,
            "suiteId": self.suite_id,
            "subject": self.subject,
            "detail": self.detail,
        }


@dataclass
class DifferentialResult:
    entries: list = field(default_factory=list)
    unresolved_failures: list = field(default_factory=list)
    regression_detected: bool = False
    zero_new_failure_delta: bool = True
    infra_mismatch: bool = False

    def counts(self) -> dict:
        out: dict = {}
        for e in self.entries:
            out[e.classification.value] = out.get(e.classification.value, 0) + 1
        return out

    def to_dict(self) -> dict:
        return {
            "entries": [e.to_dict() for e in self.entries],
            "counts": self.counts(),
            "unresolvedFailures": list(self.unresolved_failures),
            "regressionDetected": self.regression_detected,
            "zeroNewFailureDelta": self.zero_new_failure_delta,
            "infraMismatch": self.infra_mismatch,
        }
