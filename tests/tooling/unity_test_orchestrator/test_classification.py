"""Result classification matrix — Runner.classify against real repos
(spec §28 items 61-70)."""
import os
import pathlib
import shutil
import tempfile
import time
import unittest

import helpers
from tools.unity_test_orchestrator.cli import Runner
from tools.unity_test_orchestrator.models import (Platform, RunStatus,
                                                TestSuiteSpec,
                                                TerminationReason)
from tools.unity_test_orchestrator.nunit_parser import is_stale
from tools.unity_test_orchestrator.process_supervisor import ProcessRecord

PASS_XML = ('<?xml version="1.0"?><test-run testcasecount="1" '
            'result="Passed" total="1" passed="1" failed="0" skipped="0" '
            'inconclusive="0"><test-suite type="Assembly" name="A" '
            'total="1" passed="1" failed="0" skipped="0" inconclusive="0">'
            '<test-case fullname="T.A" result="Passed" duration="0.1" '
            'seed="1"/></test-suite></test-run>')
FAIL_XML = ('<?xml version="1.0"?><test-run testcasecount="1" '
            'result="Failed" total="1" passed="0" failed="1" skipped="0" '
            'inconclusive="0"><test-suite type="Assembly" name="A" '
            'total="1" passed="0" failed="1" skipped="0" inconclusive="0">'
            '<test-case fullname="T.A" result="Failed" duration="0.1">'
            '<failure><message>boom</message></failure></test-case>'
            '</test-suite></test-run>')
ZERO_XML = ('<?xml version="1.0"?><test-run testcasecount="0" '
            'result="Passed" total="0" passed="0" failed="0" skipped="0" '
            'inconclusive="0"><test-suite type="Assembly" name="A" '
            'total="0" passed="0" failed="0" skipped="0" inconclusive="0"/>'
            '</test-run>')


def _suite(**over):
    kw = dict(suite_id="s", platform=Platform.EDIT_MODE,
              test_filter="A.B", graphics=False, timeout_seconds=30,
              silence_timeout_seconds=15, minimum_test_count=1,
              required=True)
    kw.update(over)
    return TestSuiteSpec(**kw)


def _proc(exit_code=0, termination=TerminationReason.EXITED):
    r = ProcessRecord(pid=1, pgid=1)
    r.exit_code = exit_code
    r.termination_reason = termination.value
    r.end_utc = "t"
    return r


class Classification(unittest.TestCase):
    def setUp(self):
        self.repo = helpers.make_repo()
        self.addCleanup(shutil.rmtree, self.repo, True)
        self.sha = helpers.sha_of(self.repo)
        self.dir = pathlib.Path(tempfile.mkdtemp(prefix="uto-cls-"))
        self.addCleanup(shutil.rmtree, self.dir, True)
        self.runner = Runner(self.repo, "unused-plan.json",
                             self.dir / "out", compile_check=False)
        self.suite = _suite()

    def _xml(self, text=PASS_XML, name="results.xml"):
        p = self.dir / name
        p.write_text(text)
        return p

    def _classify(self, record, xml_path, log_path=None, launched=0.0):
        log = pathlib.Path(log_path or self.dir / "unity.log")
        if not log.exists():
            # classify() now requires the mandated log with a Unity
            # version line — provide the minimal honest one.
            log.write_text("Unity Editor version: 6000.3.22f1 (test)\n",
                           encoding="utf-8")
        return self.runner.classify(
            record, pathlib.Path(xml_path), log,
            self.suite, self.sha, self.repo, launched)

    # 61
    def test_clean_pass(self):
        res = self._classify(_proc(0), self._xml())
        self.assertEqual(res.status, RunStatus.PASS)
        self.assertEqual(res.total, 1)

    # 62
    def test_exit0_no_xml(self):
        res = self._classify(_proc(0), self.dir / "missing.xml")
        self.assertEqual(res.status, RunStatus.NO_XML)

    # 63
    def test_zero_tests_rejected(self):
        res = self._classify(_proc(0), self._xml(ZERO_XML))
        self.assertEqual(res.status, RunStatus.ZERO_TESTS)

    # 64
    def test_stale_xml_rejected(self):
        xml = self._xml()
        old = time.time() - 7200
        os.utime(xml, (old, old))
        self.assertTrue(is_stale(xml, time.time() - 60))
        res = self._classify(_proc(0), xml, launched=time.time() - 60)
        self.assertEqual(res.status, RunStatus.STALE_XML)

    # 65
    def test_partial_xml_rejected(self):
        res = self._classify(_proc(0), self._xml(PASS_XML[:len(PASS_XML)//2]))
        self.assertEqual(res.status, RunStatus.MALFORMED_XML)

    # 66
    def test_compile_error_overrides_pass_xml(self):
        log = self.dir / "unity.log"
        log.write_text("Assets/A.cs(1,1): error CS1002: ; expected\n")
        res = self._classify(_proc(0), self._xml(), log_path=log)
        self.assertEqual(res.status, RunStatus.COMPILE_FAILURE)

    # 67
    def test_crash_detected(self):
        res = self._classify(_proc(-11), self.dir / "none.xml")
        self.assertEqual(res.status, RunStatus.UNITY_CRASH)

    def test_crash_from_log(self):
        log = self.dir / "unity.log"
        log.write_text("Crash!!!\n")
        res = self._classify(_proc(0), self.dir / "none.xml", log_path=log)
        self.assertEqual(res.status, RunStatus.UNITY_CRASH)

    # 68
    def test_nonzero_exit_with_pass_xml_not_trusted(self):
        res = self._classify(_proc(2), self._xml())
        self.assertEqual(res.status, RunStatus.INFRA_ERROR)

    # 69
    def test_failed_xml_classified(self):
        res = self._classify(_proc(1), self._xml(FAIL_XML))
        self.assertEqual(res.status, RunStatus.TEST_FAILURE)
        self.assertEqual(res.failed, 1)
        self.assertEqual(res.test_cases[0].failure_message, "boom")

    # 70
    def test_wall_timeout_classified(self):
        res = self._classify(
            _proc(None, TerminationReason.WALL_TIMEOUT),
            self.dir / "none.xml")
        self.assertEqual(res.status, RunStatus.TIMEOUT)

    def test_silence_timeout_classified(self):
        res = self._classify(
            _proc(None, TerminationReason.SILENCE_TIMEOUT),
            self.dir / "none.xml")
        self.assertEqual(res.status, RunStatus.SILENCE_TIMEOUT)

    def test_below_minimum_count(self):
        suite = _suite(minimum_test_count=5)
        log = self.dir / "unity.log"
        log.write_text("Unity Editor version: 6000.3.22f1 (test)\n")
        res = self.runner.classify(_proc(0), self._xml(),
                                   log, suite,
                                   self.sha, self.repo, 0.0)
        self.assertEqual(res.status, RunStatus.INFRA_ERROR)

    def test_skipped_is_failure(self):
        xml = self._xml(
            '<?xml version="1.0"?><test-run testcasecount="2" '
            'result="Passed" total="2" passed="1" failed="0" skipped="1" '
            'inconclusive="0"><test-suite type="Assembly" name="A" total="2" '
            'passed="1" failed="0" skipped="1" inconclusive="0">'
            '<test-case fullname="T.A" result="Passed" duration="0.1"/>'
            '<test-case fullname="T.B" result="Skipped" duration="0" '
            'label="Ignored"/></test-suite></test-run>')
        res = self._classify(_proc(0), xml)
        self.assertEqual(res.status, RunStatus.TEST_FAILURE)

    def test_revision_drift_detected(self):
        log = self.dir / "unity.log"
        log.write_text("Unity Editor version: 6000.3.22f1 (test)\n")
        res = self.runner.classify(_proc(0), self._xml(),
                                   log, self.suite,
                                   "0" * 40, self.repo, 0.0)
        self.assertEqual(res.status, RunStatus.INFRA_ERROR)
        self.assertIn("drifted", res.detail)

    def test_package_hash_mutation_detected(self):
        before = self.runner._package_hashes(self.repo / "UnityProject")
        lock = self.repo / "UnityProject" / "Packages" / "packages-lock.json"
        lock.write_text('{"dependencies": {"mutated": {}}}\n')
        self.addCleanup(lock.write_text, '{"dependencies": {}}\n')
        log = self.dir / "unity.log"
        log.write_text("Unity Editor version: 6000.3.22f1 (test)\n")
        res = self.runner.classify(
            _proc(0), self.dir / "none.xml", log,
            self.suite, self.sha, self.repo, 0.0,
            pkg_before=before, project_path=self.repo / "UnityProject")
        self.assertEqual(res.status, RunStatus.INFRA_ERROR)
        self.assertIn("package", res.detail)

    def test_package_hash_unchanged_ok(self):
        before = self.runner._package_hashes(self.repo / "UnityProject")
        log = self.dir / "unity.log"
        log.write_text("Unity Editor version: 6000.3.22f1 (test)\n"
                       "[Package Manager] Restoring resolved packages "
                       "state from cache\n")
        res = self.runner.classify(
            _proc(0), self.dir / "none.xml", log,
            self.suite, self.sha, self.repo, 0.0,
            pkg_before=before, project_path=self.repo / "UnityProject")
        self.assertNotIn("package", res.detail)

    def test_build_marker_overrides(self):
        log = self.dir / "unity.log"
        log.write_text("BuildPipeline.BuildPlayer started\n")
        res = self._classify(_proc(0), self._xml(), log_path=log)
        self.assertEqual(res.status, RunStatus.INFRA_ERROR)
        self.assertIn("build", res.detail)

    # QA-2 M1: root counter lying about a failed case → never PASS
    def test_root_counter_contradicts_cases(self):
        xml = self._xml(
            '<?xml version="1.0"?><test-run testcasecount="1" '
            'result="Passed" total="1" passed="1" failed="0" skipped="0" '
            'inconclusive="0"><test-suite type="Assembly" name="A">'
            '<test-case fullname="T.A" result="Failed" duration="0.1">'
            '<failure><message>boom</message></failure></test-case>'
            '</test-suite></test-run>')
        res = self._classify(_proc(0), xml)
        self.assertEqual(res.status, RunStatus.MALFORMED_XML)

    # QA-2 M2 / QA-3 M8: fatal abort signature must gate the suite
    def test_batchmode_abort_is_infra(self):
        log = self.dir / "unity.log"
        log.write_text("Unity Editor version: 6000.3.22f1 (test)\n"
                       "Aborting batchmode\n")
        res = self._classify(_proc(0), self._xml(), log_path=log)
        self.assertEqual(res.status, RunStatus.INFRA_ERROR)

    # QA-2 M3: playmode prep failure signature must gate the suite
    def test_playmode_prep_failure_is_infra(self):
        log = self.dir / "unity.log"
        log.write_text("Unity Editor version: 6000.3.22f1 (test)\n"
                       "SaveCurrentModifiedScenesIfUserWantsTo was called\n")
        res = self._classify(_proc(0), self._xml(), log_path=log)
        self.assertEqual(res.status, RunStatus.INFRA_ERROR)

    # QA-2 M4: warning fingerprints not in allowedWarnings fail the suite
    def test_unexpected_warning_fails_suite(self):
        log = self.dir / "unity.log"
        log.write_text("Unity Editor version: 6000.3.22f1 (test)\n"
                       "NullReferenceException: at X.Y()\n")
        res = self._classify(_proc(0), self._xml(), log_path=log)
        self.assertEqual(res.status, RunStatus.TEST_FAILURE)
        self.assertIn("unexpected warning", res.detail)

    def test_allowlisted_warning_passes(self):
        from tools.unity_test_orchestrator.log_parser import normalize_line
        fp = normalize_line("NullReferenceException: at X.Y()")
        suite = _suite(allowed_warnings=(fp,))
        log = self.dir / "unity.log"
        log.write_text("Unity Editor version: 6000.3.22f1 (test)\n"
                       "NullReferenceException: at X.Y()\n")
        res = self.runner.classify(_proc(0), self._xml(), log, suite,
                                   self.sha, self.repo, 0.0)
        self.assertEqual(res.status, RunStatus.PASS)

    # QA-2 m3: a mandated -logFile that never appeared is not trustworthy
    def test_missing_log_is_infra(self):
        res = self.runner.classify(
            _proc(0), self._xml(), self.dir / "never-written.log",
            self.suite, self.sha, self.repo, 0.0)
        self.assertEqual(res.status, RunStatus.INFRA_ERROR)
        self.assertIn("logFile", res.detail)

    # QA-2 M5: log must report the resolved Unity version
    def test_version_mismatch_is_infra(self):
        from tools.unity_test_orchestrator.unity_command import UnityBinary
        self.runner.binary = UnityBinary(
            path="/fake/Unity", version="6000.3.22f1",
            project_version_sha256="", packages_lock_sha256="")
        log = self.dir / "unity.log"
        log.write_text("Unity Editor version: 2022.3.1f1 (other)\n")
        res = self._classify(_proc(0), self._xml(), log_path=log)
        self.assertEqual(res.status, RunStatus.INFRA_ERROR)
        self.assertIn("version mismatch", res.detail)

    def test_version_line_absent_is_infra(self):
        log = self.dir / "unity.log"
        log.write_text("just some output\n")
        res = self._classify(_proc(0), self._xml(), log_path=log)
        self.assertEqual(res.status, RunStatus.INFRA_ERROR)
        self.assertIn("version", res.detail)

    # QA-2 m9: nan/inf durations must not reach JSON evidence
    def test_nan_duration_sanitized(self):
        xml = self._xml(
            '<?xml version="1.0"?><test-run testcasecount="1" '
            'result="Passed" total="1" passed="1" failed="0" skipped="0" '
            'inconclusive="0"><test-suite type="Assembly" name="A">'
            '<test-case fullname="T.A" result="Passed" duration="nan"/>'
            '</test-suite></test-run>')
        res = self._classify(_proc(0), xml)
        self.assertEqual(res.status, RunStatus.PASS)
        self.assertEqual(res.test_cases[0].duration, 0.0)


if __name__ == "__main__":
    unittest.main()
