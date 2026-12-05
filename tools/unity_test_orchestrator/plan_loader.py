"""JSON test-plan loading and strict validation (schemaVersion 1)."""
from __future__ import annotations

import hashlib
import json
import math
import pathlib
import re

from .models import Platform, TestPlan, TestSuiteSpec

SUITE_ID_RE = re.compile(r"[A-Za-z0-9][A-Za-z0-9._-]{0,127}\Z")
FILTER_RE = re.compile(r"[A-Za-z0-9_.,:*() \[\]-]+\Z")
UNITY_VERSION_RE = re.compile(r"\d+\.\d+\.\d+[abf]\d+\Z")

ALLOWED_TOP_KEYS = {"schemaVersion", "project", "unity", "suites", "description"}
ALLOWED_UNITY_KEYS = {"versionFromProject", "version"}
ALLOWED_SUITE_KEYS = {
    "id", "platform", "filter", "graphics", "timeoutSeconds",
    "silenceTimeoutSeconds", "minimumTestCount", "required",
    "processIsolation", "allowedWarnings", "maxRetries",
    "durationRegressionFactor",
}

# Tokens that must never appear inside any plan string value: they would turn
# the orchestrated Unity invocation into a build or arbitrary method call.
FORBIDDEN_VALUE_TOKENS = (
    "-buildtarget",
    "-buildplayer",
    "-executemethod",
    "-exportpackage",
    "-importpackage",
    "-createproject",
    "buildpipeline",
    "-batchmode",  # plans never inject raw argv
    "-runtests",
    "-projectpath",
    "-logfile",
    "-testresults",
    "-testplatform",
    "-testfilter",
    "-nographics",
    "-quit",
)


class PlanError(ValueError):
    """Raised for any plan validation failure (CLI exit code 5)."""


def _err(msg: str) -> PlanError:
    return PlanError(msg)


def _check_no_forbidden(value, where: str) -> None:
    """Flag-shaped tokens must match as standalone tokens, not substrings —
    'BuildPipelineTests.Foo' or 'editmode-runtests' are legitimate strings
    that must not trip the scan; '-buildTarget' as a word is the threat.
    """
    if isinstance(value, str):
        low = value.lower()
        for token in FORBIDDEN_VALUE_TOKENS:
            if token.startswith("-"):
                pat = r"(?<![\w./\\-])" + re.escape(token) + r"(?![\w.=-])"
            else:
                pat = (r"(?<![\w.\\/-])" + re.escape(token)
                       + r"(?![\w.-])")
            if re.search(pat, low):
                raise _err(f"{where}: forbidden token {token.strip()!r} "
                           f"in value")
    elif isinstance(value, list):
        for i, item in enumerate(value):
            _check_no_forbidden(item, f"{where}[{i}]")
    elif isinstance(value, dict):
        for k, v in value.items():
            _check_no_forbidden(v, f"{where}.{k}")


def _require(cond: bool, msg: str) -> None:
    if not cond:
        raise _err(msg)


def _positive_number(value, name: str) -> float:
    _require(isinstance(value, (int, float)) and not isinstance(value, bool)
             and math.isfinite(value),
             f"{name} must be a finite number")
    _require(value > 0, f"{name} must be > 0")
    return float(value)


def _parse_suite(raw, index: int) -> TestSuiteSpec:
    where = f"suites[{index}]"
    _require(isinstance(raw, dict), f"{where} must be an object")
    unknown = set(raw) - ALLOWED_SUITE_KEYS
    _require(not unknown, f"{where}: unknown keys {sorted(unknown)}")

    suite_id = raw.get("id")
    _require(isinstance(suite_id, str) and SUITE_ID_RE.match(suite_id or ""),
             f"{where}.id must match {SUITE_ID_RE.pattern}")

    platform_raw = raw.get("platform")
    try:
        platform = Platform(platform_raw)
    except ValueError:
        raise _err(f"{where}.platform must be EditMode or PlayMode, "
                   f"got {platform_raw!r}")

    test_filter = raw.get("filter")
    _require(isinstance(test_filter, str) and test_filter.strip(),
             f"{where}.filter is required")
    _require(FILTER_RE.match(test_filter) is not None,
             f"{where}.filter contains forbidden characters")

    graphics = raw.get("graphics")
    _require(isinstance(graphics, bool), f"{where}.graphics must be boolean")

    timeout = _positive_number(raw.get("timeoutSeconds"), f"{where}.timeoutSeconds")
    # Silence timeout defaults to a bounded 300s — the suite must produce
    # log activity at least that often; the wall timeout still bounds the
    # whole run.
    silence = _positive_number(raw.get("silenceTimeoutSeconds", 300),
                               f"{where}.silenceTimeoutSeconds")

    minimum = raw.get("minimumTestCount")
    _require(isinstance(minimum, int) and not isinstance(minimum, bool),
             f"{where}.minimumTestCount must be an integer")
    _require(minimum >= 1, f"{where}.minimumTestCount must be >= 1")

    required = raw.get("required", True)
    _require(isinstance(required, bool), f"{where}.required must be boolean")

    isolation = raw.get("processIsolation", "suite")
    _require(isolation == "suite",
             f"{where}.processIsolation only supports 'suite'")

    allowed = raw.get("allowedWarnings", [])
    _require(isinstance(allowed, list) and all(isinstance(w, str) for w in allowed),
             f"{where}.allowedWarnings must be a list of fingerprint strings")
    _check_no_forbidden(allowed, f"{where}.allowedWarnings")

    retries = raw.get("maxRetries", 0)
    _require(isinstance(retries, int) and not isinstance(retries, bool)
             and 0 <= retries <= 10,
             f"{where}.maxRetries must be an integer in 0..10")

    factor = raw.get("durationRegressionFactor", 2.0)
    _require(isinstance(factor, (int, float)) and not isinstance(factor, bool)
             and math.isfinite(factor) and factor > 1.0,
             f"{where}.durationRegressionFactor must be a finite "
             f"number > 1")

    return TestSuiteSpec(
        suite_id=suite_id,
        platform=platform,
        test_filter=test_filter.strip(),
        graphics=graphics,
        timeout_seconds=timeout,
        silence_timeout_seconds=silence,
        minimum_test_count=minimum,
        required=required,
        process_isolation=isolation,
        allowed_warnings=tuple(allowed),
        max_retries=retries,
        duration_regression_factor=float(factor),
    )


def plan_sha256(raw_text: str) -> str:
    """Canonical hash of the plan file contents (deterministic key order)."""
    obj = json.loads(raw_text)
    canonical = json.dumps(obj, sort_keys=True, separators=(",", ":"))
    return hashlib.sha256(canonical.encode("utf-8")).hexdigest()


def load_plan(path) -> TestPlan:
    """Load and validate a plan file. Raises PlanError on any violation."""
    path = pathlib.Path(path)
    try:
        text = path.read_text(encoding="utf-8")
    except OSError as exc:
        raise _err(f"cannot read plan {path}: {exc}")
    try:
        raw = json.loads(text)
    except json.JSONDecodeError as exc:
        raise _err(f"plan {path} is not valid JSON: {exc}")
    _require(isinstance(raw, dict), "plan root must be an object")
    unknown = set(raw) - ALLOWED_TOP_KEYS
    _require(not unknown, f"plan: unknown top-level keys {sorted(unknown)}")
    _check_no_forbidden(raw, "plan")

    _require(raw.get("schemaVersion") == 1,
             f"schemaVersion must be 1, got {raw.get('schemaVersion')!r}")

    project = raw.get("project")
    _require(isinstance(project, str) and project
             and project not in (".", "..", "/")
             and not project.startswith(("/", "\\"))
             and ".." not in pathlib.PurePosixPath(project).parts,
             f"project must be a contained relative path, got {project!r}")

    unity = raw.get("unity", {})
    _require(isinstance(unity, dict), "unity must be an object")
    unknown = set(unity) - ALLOWED_UNITY_KEYS
    _require(not unknown, f"unity: unknown keys {sorted(unknown)}")
    version_from_project = unity.get("versionFromProject", True)
    _require(isinstance(version_from_project, bool),
             "unity.versionFromProject must be boolean")
    unity_version = unity.get("version", "")
    if not version_from_project:
        _require(isinstance(unity_version, str)
                 and UNITY_VERSION_RE.match(unity_version or "") is not None,
                 f"unity.version must look like 6000.3.22f1, got {unity_version!r}")
    else:
        unity_version = ""

    suites_raw = raw.get("suites")
    _require(isinstance(suites_raw, list) and suites_raw,
             "suites must be a non-empty list")
    suites = tuple(_parse_suite(s, i) for i, s in enumerate(suites_raw))
    seen = set()
    for s in suites:
        _require(s.suite_id not in seen, f"duplicate suite id {s.suite_id!r}")
        seen.add(s.suite_id)

    return TestPlan(
        schema_version=1,
        project=project,
        version_from_project=version_from_project,
        unity_version=unity_version,
        suites=suites,
        plan_sha256=plan_sha256(text),
    )


def validate_plan_file(path) -> TestPlan:
    return load_plan(path)
