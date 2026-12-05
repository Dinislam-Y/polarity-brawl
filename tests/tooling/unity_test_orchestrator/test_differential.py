"""Differential matrix (spec §28 items 71-78)."""
import unittest

from tools.unity_test_orchestrator.differential import (
    DifferentialEngine, diff_exit_code, normalize_for_compare)
from tools.unity_test_orchestrator.models import (DiffClass, RunStatus,
                                                SuiteResult,
                                                TestCaseResult,
                                                WarningFingerprint)


def _case(name="T.A", result="Passed", msg="", duration=0.1):
    return TestCaseResult(fullname=name, result=result, duration=duration,
                          seed=1, failure_message=msg,
                          stack_trace="st" if msg else "", output="")


def _suite(sid="s", cases=(), status=RunStatus.PASS, warnings=(),
           revision="r" * 40):
    return SuiteResult(suite_id=sid, revision=revision, status=status,
                       test_cases=list(cases), warnings=list(warnings))


def _env(**over):
    env = {"unityVersion": "6000.3.22f1", "unityPath": "/U",
           "graphics": False, "platform": "EditMode",
           "testFilter": "A.B", "timeoutSeconds": 30,
           "silenceTimeoutSeconds": 15}
    env.update(over)
    return env


def _warn(fp, cat="warning"):
    return WarningFingerprint(category=cat, fingerprint=fp, count=1,
                              sample=fp)


class Differential(unittest.TestCase):
    def setUp(self):
        self.engine = DifferentialEngine()
        self.env = _env()

    def _classes(self, diff):
        return [e.classification for e in diff.entries]

    # 71
    def test_new_failure(self):
        d = self.engine.compare(
            _suite(cases=[_case("T.A")]),
            _suite(cases=[_case("T.A"), _case("T.B", "Failed", "boom")],
                   status=RunStatus.TEST_FAILURE),
            self.env, self.env)
        classes = self._classes(d)
        self.assertIn(DiffClass.NEW_IN_CANDIDATE, classes)
        self.assertIn(DiffClass.CANDIDATE_NEW_FAILURE, classes)
        self.assertTrue(d.regression_detected)
        self.assertFalse(d.zero_new_failure_delta)

    def test_existing_test_newly_failing(self):
        d = self.engine.compare(
            _suite(cases=[_case("T.A")]),
            _suite(cases=[_case("T.A", "Failed", "boom")],
                   status=RunStatus.TEST_FAILURE),
            self.env, self.env)
        self.assertIn(DiffClass.CANDIDATE_NEW_FAILURE, self._classes(d))
        self.assertTrue(d.regression_detected)

    # 72
    def test_fixed_failure(self):
        d = self.engine.compare(
            _suite(cases=[_case("T.A", "Failed", "x")]),
            _suite(cases=[_case("T.A")]), self.env, self.env)
        self.assertEqual(self._classes(d), [DiffClass.CANDIDATE_FIXED])
        self.assertFalse(d.regression_detected)

    # 73
    def test_persistent_failure(self):
        d = self.engine.compare(
            _suite(cases=[_case("T.A", "Failed", "x")],
                   status=RunStatus.TEST_FAILURE),
            _suite(cases=[_case("T.A", "Failed", "x")],
                   status=RunStatus.TEST_FAILURE),
            self.env, self.env)
        self.assertEqual(self._classes(d), [DiffClass.PERSISTENT_FAILURE])
        self.assertFalse(d.regression_detected)
        self.assertEqual(d.unresolved_failures, ["T.A"])

    # 74
    def test_changed_failure(self):
        d = self.engine.compare(
            _suite(cases=[_case("T.A", "Failed", "old reason")]),
            _suite(cases=[_case("T.A", "Failed", "new reason")],
                   status=RunStatus.TEST_FAILURE),
            self.env, self.env)
        self.assertEqual(self._classes(d), [DiffClass.CHANGED_FAILURE])

    def test_changed_failure_path_normalized(self):
        # Same semantic failure, different absolute paths → persistent.
        d = self.engine.compare(
            _suite(cases=[_case("T.A", "Failed",
                                "at /Users/a/wt/Assets/X.cs boom")]),
            _suite(cases=[_case("T.A", "Failed",
                                "at /Users/b/wt/Assets/X.cs boom")],
                   status=RunStatus.TEST_FAILURE),
            self.env, self.env)
        self.assertEqual(self._classes(d), [DiffClass.PERSISTENT_FAILURE])

    # 75
    def test_missing_candidate_test(self):
        d = self.engine.compare(
            _suite(cases=[_case("T.A"), _case("T.B")]),
            _suite(cases=[_case("T.A")]), self.env, self.env)
        self.assertEqual(self._classes(d), [DiffClass.MISSING_IN_CANDIDATE])

    # 76
    def test_new_candidate_test(self):
        d = self.engine.compare(
            _suite(cases=[_case("T.A")]),
            _suite(cases=[_case("T.A"), _case("T.B")]),
            self.env, self.env)
        self.assertEqual(self._classes(d), [DiffClass.NEW_IN_CANDIDATE])
        self.assertFalse(d.regression_detected)

    # 77
    def test_warning_deltas(self):
        d = self.engine.compare(
            _suite(warnings=[_warn("fp-a")]),
            _suite(warnings=[_warn("fp-a"), _warn("fp-b")]),
            self.env, self.env)
        self.assertIn(DiffClass.NEW_WARNING, self._classes(d))
        d2 = self.engine.compare(
            _suite(warnings=[_warn("fp-a"), _warn("fp-b")]),
            _suite(warnings=[_warn("fp-a")]),
            self.env, self.env)
        self.assertIn(DiffClass.REMOVED_WARNING, self._classes(d2))

    # 78
    def test_zero_delta_not_pass(self):
        d = self.engine.compare(
            _suite(cases=[_case("T.A", "Failed", "x")],
                   status=RunStatus.TEST_FAILURE),
            _suite(cases=[_case("T.A", "Failed", "x")],
                   status=RunStatus.TEST_FAILURE),
            self.env, self.env)
        self.assertTrue(d.zero_new_failure_delta)
        self.assertFalse(d.regression_detected)
        self.assertTrue(d.unresolved_failures)
        # Zero delta + failed candidate → exit 2, never 0.
        self.assertEqual(diff_exit_code(d, RunStatus.TEST_FAILURE), 2)

    def test_env_mismatch(self):
        d = self.engine.compare(
            _suite(), _suite(), self.env, _env(unityVersion="6000.3.21f1"))
        self.assertIn(DiffClass.INFRA_MISMATCH, self._classes(d))
        self.assertTrue(d.infra_mismatch)

    # QA-2 m7: a candidate that bumps ProjectVersion.txt under the same
    # resolved binary is an environment mismatch, not a silent rerun
    def test_project_version_drift_is_mismatch(self):
        d = self.engine.compare(
            _suite(), _suite(), self.env,
            _env(projectVersionSha256="deadbeef"))
        self.assertIn(DiffClass.INFRA_MISMATCH, self._classes(d))
        self.assertTrue(d.infra_mismatch)

    # QA-2 m5/m6: timeout/crash candidate statuses map to exit 4
    def test_diff_exit_code_timeout(self):
        d = self.engine.compare(_suite(), _suite(), self.env, self.env)
        self.assertEqual(diff_exit_code(d, RunStatus.TIMEOUT), 4)
        self.assertEqual(diff_exit_code(d, RunStatus.UNITY_CRASH), 4)

    def test_exit_codes(self):
        d = self.engine.compare(
            _suite(cases=[_case("T.A")]),
            _suite(cases=[_case("T.A", "Failed", "x")],
                   status=RunStatus.TEST_FAILURE),
            self.env, self.env)
        self.assertEqual(diff_exit_code(d, RunStatus.TEST_FAILURE), 7)
        clean = self.engine.compare(_suite(cases=[_case("T.A")]),
                                    _suite(cases=[_case("T.A")]),
                                    self.env, self.env)
        self.assertEqual(diff_exit_code(clean, RunStatus.PASS), 0)

    # QA-2 retest: a base-failing test that vanished from a green
    # candidate is unresolved evidence loss — never exit 0. (Candidate's
    # own failures already gate via cand_status.)
    def test_vanished_failing_test_gates_pass(self):
        d = self.engine.compare(
            _suite(cases=[_case("T.A", "Failed", "x")],
                   status=RunStatus.TEST_FAILURE),
            _suite(cases=[], status=RunStatus.PASS),
            self.env, self.env)
        self.assertIn(DiffClass.MISSING_IN_CANDIDATE, self._classes(d))
        self.assertTrue(d.unresolved_failures)
        self.assertEqual(diff_exit_code(d, RunStatus.PASS), 7)

    def test_infra_mismatch_gates_exit_code(self):
        d = self.engine.compare(
            _suite(), _suite(), self.env, _env(unityVersion="9.9.9"))
        self.assertEqual(diff_exit_code(d, RunStatus.PASS), 3)

    def test_duration_regression(self):
        d = self.engine.compare(
            _suite(cases=[_case("T.A", duration=0.5)]),
            _suite(cases=[_case("T.A", duration=3.0)]),
            self.env, self.env, duration_factor=2.0)
        self.assertIn(DiffClass.DURATION_REGRESSION, self._classes(d))

    def test_duration_within_factor_ok(self):
        d = self.engine.compare(
            _suite(cases=[_case("T.A", duration=1.0)]),
            _suite(cases=[_case("T.A", duration=1.5)]),
            self.env, self.env, duration_factor=2.0)
        self.assertNotIn(DiffClass.DURATION_REGRESSION, self._classes(d))

    def test_normalize_for_compare(self):
        a = normalize_for_compare(
            "2026-09-22T10:00:00Z pid=42 /Users/x/Assets/A.cs boom")
        self.assertNotIn("42", a)
        self.assertNotIn("/Users/x", a)
        self.assertIn("boom", a)


if __name__ == "__main__":
    unittest.main()
