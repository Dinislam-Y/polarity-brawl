"""Plan validation matrix (spec §28 items 1-10 + contract extras)."""
import json
import pathlib
import tempfile
import unittest

from tools.unity_test_orchestrator import plan_loader
from tools.unity_test_orchestrator.plan_loader import PlanError, load_plan
from tools.unity_test_orchestrator.models import Platform


def _write(obj) -> str:
    fd, path = tempfile.mkstemp(suffix=".json")
    with open(fd, "w") as fh:
        json.dump(obj, fh)
    return path


def _suite(**over):
    s = {"id": "s1", "platform": "EditMode", "filter": "A.B.C",
         "graphics": False, "timeoutSeconds": 300,
         "silenceTimeoutSeconds": 120, "minimumTestCount": 1,
         "required": True, "processIsolation": "suite"}
    s.update(over)
    return s


def _plan(**over):
    p = {"schemaVersion": 1, "project": "UnityProject",
         "unity": {"versionFromProject": True}, "suites": [_suite()]}
    p.update(over)
    return p


class PlanValidation(unittest.TestCase):
    # 1
    def test_valid_plan_loads(self):
        plan = load_plan(_write(_plan()))
        self.assertEqual(plan.schema_version, 1)
        self.assertEqual(plan.suites[0].platform, Platform.EDIT_MODE)
        self.assertTrue(plan.plan_sha256)

    # 2
    def test_duplicate_id_rejected(self):
        with self.assertRaises(PlanError):
            load_plan(_write(_plan(suites=[_suite(id="x"),
                                           _suite(id="x")])))

    # 3
    def test_missing_filter_rejected(self):
        s = _suite()
        del s["filter"]
        with self.assertRaises(PlanError):
            load_plan(_write(_plan(suites=[s])))

    # 4
    def test_zero_timeout_rejected(self):
        with self.assertRaises(PlanError):
            load_plan(_write(_plan(suites=[_suite(timeoutSeconds=0)])))

    # 5
    def test_invalid_platform_rejected(self):
        with self.assertRaises(PlanError):
            load_plan(_write(_plan(suites=[_suite(platform="Playtests")])))

    # 6
    def test_invalid_graphics_rejected(self):
        with self.assertRaises(PlanError):
            load_plan(_write(_plan(suites=[_suite(graphics="no")])))

    # 7
    def test_zero_minimum_count_rejected(self):
        with self.assertRaises(PlanError):
            load_plan(_write(_plan(suites=[_suite(minimumTestCount=0)])))

    # 8
    def test_shell_injection_rejected(self):
        with self.assertRaises(PlanError):
            load_plan(_write(_plan(
                suites=[_suite(filter="A.B; rm -rf /")])))

    # 9
    def test_build_flags_rejected(self):
        for tok in ("-buildTarget", "-buildPlayer", "-executeMethod",
                    "-exportPackage", "-importPackage", "-createProject",
                    "-batchmode"):
            with self.assertRaises(PlanError, msg=tok):
                load_plan(_write(_plan(
                    suites=[_suite(filter=f"A.B {tok} StandaloneOSX")])))

    # QA-3 m10: non-finite numbers must not slip past JSON extensions
    def test_infinite_timeout_rejected(self):
        p = pathlib.Path(tempfile.mktemp(suffix=".json"))
        p.write_text(json.dumps(_plan(
            suites=[_suite(timeoutSeconds=float("inf"))])))
        with self.assertRaises(PlanError):
            load_plan(p)

    def test_silence_timeout_defaults_bounded(self):
        raw = _plan()
        for s in raw["suites"]:
            s.pop("silenceTimeoutSeconds", None)
        plan = load_plan(_write(raw))
        self.assertEqual(plan.suites[0].silence_timeout_seconds, 300.0)

    # 10
    def test_path_escape_rejected(self):
        for bad in ("../x", "/abs", "..", "/"):
            with self.assertRaises(PlanError, msg=bad):
                load_plan(_write(_plan(project=bad)))

    # extras
    def test_bad_schema_version(self):
        with self.assertRaises(PlanError):
            load_plan(_write(_plan(schemaVersion=2)))

    def test_non_dict_plan(self):
        with self.assertRaises(PlanError):
            load_plan(_write([1, 2]))

    def test_empty_suites(self):
        with self.assertRaises(PlanError):
            load_plan(_write(_plan(suites=[])))

    def test_unknown_top_key(self):
        with self.assertRaises(PlanError):
            load_plan(_write(_plan(evil=True)))

    def test_unknown_suite_key(self):
        with self.assertRaises(PlanError):
            load_plan(_write(_plan(suites=[_suite(shell="rm -rf")])))

    def test_negative_retries_rejected(self):
        with self.assertRaises(PlanError):
            load_plan(_write(_plan(suites=[_suite(maxRetries=-1)])))

    def test_explicit_unity_version(self):
        plan = load_plan(_write(_plan(
            unity={"versionFromProject": False,
                   "version": "6000.3.22f1"})))
        self.assertEqual(plan.unity_version, "6000.3.22f1")

    def test_bad_unity_version(self):
        with self.assertRaises(PlanError):
            load_plan(_write(_plan(
                unity={"versionFromProject": False, "version": "latest"})))

    def test_plan_hash_deterministic(self):
        text = json.dumps(_plan(), sort_keys=True)
        p = pathlib.Path(tempfile.mktemp(suffix=".json"))
        p.write_text(text)
        a = load_plan(p).plan_sha256
        p.write_text(json.dumps(json.loads(text), sort_keys=True))
        b = load_plan(p).plan_sha256
        self.assertEqual(a, b)

    def test_missing_file(self):
        with self.assertRaises(PlanError):
            load_plan("/nonexistent/plan.json")


if __name__ == "__main__":
    unittest.main()
