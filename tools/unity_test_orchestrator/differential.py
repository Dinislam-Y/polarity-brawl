"""Base↔candidate differential engine.

Both revisions run with identical plan/Unity/graphics/environment/timeouts/
filters/isolation. Comparison normalizes absolute workspace paths, PIDs and
timestamps only; semantic message text is retained.

Critical rule: identical failures on base and candidate mean ZERO NEW FAILURE
DELTA — never a regression PASS. Unresolved failures are always named.
"""
from __future__ import annotations

import re

from .log_parser import _ABS_PATH, _BRACKET_TS, _KV_NUM, _PID, _TS
from .models import (DiffClass, DiffEntry, DifferentialResult, RunStatus,
                     SuiteResult)


def normalize_for_compare(text: str) -> str:
    s = (text or "").strip()
    s = _TS.sub("<TS>", s)
    s = _BRACKET_TS.sub("[<TS>]", s)
    s = _KV_NUM.sub(r"\1<N>", s)
    s = _PID.sub("pid=<PID>", s)
    s = _ABS_PATH.sub("<PATH>", s)
    s = re.sub(r"\s+", " ", s)
    return s


class DifferentialEngine:
    def compare(self, base: SuiteResult, cand: SuiteResult,
                env_base: dict, env_cand: dict,
                duration_factor: float = 2.0) -> DifferentialResult:
        result = DifferentialResult()
        self._check_environment(result, base.suite_id, env_base, env_cand)
        self._compare_tests(result, base, cand, duration_factor)
        self._compare_warnings(result, base, cand)
        for c in cand.test_cases:
            if c.failed:
                result.unresolved_failures.append(c.fullname)
        result.regression_detected = any(
            e.classification == DiffClass.CANDIDATE_NEW_FAILURE
            for e in result.entries)
        result.zero_new_failure_delta = not result.regression_detected
        return result

    def _check_environment(self, result: DifferentialResult, suite_id: str,
                           env_base: dict, env_cand: dict) -> None:
        keys = ("unityVersion", "unityPath", "projectVersionSha256",
                "planSha256", "graphics", "platform", "testFilter",
                "timeoutSeconds", "silenceTimeoutSeconds")
        for k in keys:
            if env_base.get(k) != env_cand.get(k):
                result.entries.append(DiffEntry(
                    DiffClass.INFRA_MISMATCH, suite_id, k,
                    f"base={env_base.get(k)!r} candidate={env_cand.get(k)!r}"))
                result.infra_mismatch = True

    def _compare_tests(self, result: DifferentialResult, base: SuiteResult,
                       cand: SuiteResult, factor: float) -> None:
        sid = cand.suite_id or base.suite_id
        base_map = {c.fullname: c for c in base.test_cases}
        cand_map = {c.fullname: c for c in cand.test_cases}
        for name in sorted(set(base_map) | set(cand_map)):
            b = base_map.get(name)
            c = cand_map.get(name)
            if b is not None and c is None:
                result.entries.append(DiffEntry(
                    DiffClass.MISSING_IN_CANDIDATE, sid, name,
                    "failed in base" if b.failed else ""))
                if b.failed:
                    # A previously-failing test that silently vanished in
                    # the candidate is unresolved evidence loss — never a
                    # clean pass.
                    result.unresolved_failures.append(
                        f"{name} (removed in candidate, was failing)")
                continue
            if b is None and c is not None:
                result.entries.append(DiffEntry(
                    DiffClass.NEW_IN_CANDIDATE, sid, name))
                if c.failed:
                    # A brand-new test that fails in the candidate is still a
                    # candidate-caused failure — it must trip regression.
                    result.entries.append(DiffEntry(
                        DiffClass.CANDIDATE_NEW_FAILURE, sid, name,
                        "new test fails in candidate: "
                        + normalize_for_compare(c.failure_message)[:300]))
                continue
            assert b is not None and c is not None
            b_fail, c_fail = b.failed, c.failed
            if b_fail and c_fail:
                if normalize_for_compare(b.failure_message) != \
                        normalize_for_compare(c.failure_message):
                    result.entries.append(DiffEntry(
                        DiffClass.CHANGED_FAILURE, sid, name,
                        "failure message changed"))
                else:
                    result.entries.append(DiffEntry(
                        DiffClass.PERSISTENT_FAILURE, sid, name,
                        normalize_for_compare(c.failure_message)[:300]))
            elif b_fail and not c_fail:
                result.entries.append(DiffEntry(
                    DiffClass.CANDIDATE_FIXED, sid, name))
            elif not b_fail and c_fail:
                result.entries.append(DiffEntry(
                    DiffClass.CANDIDATE_NEW_FAILURE, sid, name,
                    normalize_for_compare(c.failure_message)[:300]))
            else:
                # both passed — duration regression check
                if b.duration > 0 and c.duration > max(
                        b.duration * factor, b.duration + 1.0):
                    result.entries.append(DiffEntry(
                        DiffClass.DURATION_REGRESSION, sid, name,
                        f"{b.duration:.3f}s -> {c.duration:.3f}s"))

    def _compare_warnings(self, result: DifferentialResult,
                          base: SuiteResult, cand: SuiteResult) -> None:
        sid = cand.suite_id or base.suite_id
        base_fps = {w.fingerprint for w in base.warnings}
        cand_fps = {w.fingerprint for w in cand.warnings}
        for fp in sorted(cand_fps - base_fps):
            result.entries.append(DiffEntry(
                DiffClass.NEW_WARNING, sid, fp))
        for fp in sorted(base_fps - cand_fps):
            result.entries.append(DiffEntry(
                DiffClass.REMOVED_WARNING, sid, fp))


def diff_exit_code(diff: DifferentialResult, cand_status: RunStatus) -> int:
    if diff.infra_mismatch:
        return 3  # divergent environment — comparison is non-evidence
    if diff.regression_detected:
        return 7
    # A base-failing test that silently vanished from the candidate is
    # unresolved evidence loss — a passing candidate must not exit 0.
    # (Candidate's own failed cases are already gated by cand_status.)
    if cand_status == RunStatus.PASS and any(
            e.classification == DiffClass.MISSING_IN_CANDIDATE
            and e.detail for e in diff.entries):
        return 7
    if cand_status == RunStatus.PASS:
        return 0
    if cand_status in (RunStatus.TIMEOUT, RunStatus.SILENCE_TIMEOUT,
                       RunStatus.UNITY_CRASH, RunStatus.PROCESS_LOST,
                       RunStatus.CANCELLED):
        return 4
    if cand_status in (RunStatus.TEST_FAILURE, RunStatus.ZERO_TESTS):
        return 2
    if cand_status == RunStatus.LOCK_CONFLICT:
        return 8
    return 3  # infra family: compile/xml/no-xml/stale/infra errors
