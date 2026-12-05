"""State/resume/evidence/verify matrix (spec §28 items 79-88)."""
import json
import os
import pathlib
import tempfile
import time
import unittest

from tools.unity_test_orchestrator import evidence
from tools.unity_test_orchestrator.evidence import (MANIFEST_NAME,
                                                  sha256_file, write_json,
                                                  write_manifest)
from tools.unity_test_orchestrator.models import RunPhase, RunStatus
from tools.unity_test_orchestrator.resume import (ResumeError,
                                                  load_and_verify)
from tools.unity_test_orchestrator.state import JsonStateStore, StateError
from tools.unity_test_orchestrator.verify import (VerifyError,
                                                verify_evidence)


class StateStore(unittest.TestCase):
    def setUp(self):
        self.dir = pathlib.Path(tempfile.mkdtemp(prefix="uto-state-"))
        self.path = self.dir / "state.json"
        self.store = JsonStateStore(self.path)

    # 79
    def test_atomic_write(self):
        self.store.data["runId"] = "r1"
        self.store.save()
        self.assertTrue(self.path.exists())
        self.assertFalse(list(self.dir.glob(".state-*.tmp")))
        loaded = JsonStateStore(self.path).load()
        self.assertEqual(loaded["runId"], "r1")

    # 80
    def test_resume_after_interrupt_pending(self):
        self.store.data["runId"] = "r1"
        self.store.suite("a").update({"status": "RUNNING",
                                      "pid": 2_000_000_020,
                                      "processStart": ""})
        self.store.save()
        report = load_and_verify(self.path)
        self.assertIn("a", report["pending"])
        self.assertEqual(report["liveProcesses"], [])

    # 81
    def test_completed_suite_skipped(self):
        xml = self.dir / "r.xml"
        xml.write_text("<x/>")
        log = self.dir / "u.log"
        log.write_text("l\n")
        self.store.data["runId"] = "r1"
        self.store.suite("a").update({
            "status": RunStatus.PASS.value,
            "xmlPath": str(xml), "xmlSha256": sha256_file(xml),
            "logPath": str(log), "logSha256": sha256_file(log)})
        self.store.save()
        report = load_and_verify(self.path)
        self.assertIn("a", report["skipped"])
        self.assertNotIn("a", report["pending"])

    # 82
    def test_tampered_xml_detected(self):
        xml = self.dir / "r.xml"
        xml.write_text("<x/>")
        log = self.dir / "u.log"
        log.write_text("l\n")
        self.store.suite("a").update({
            "status": RunStatus.PASS.value,
            "xmlPath": str(xml), "xmlSha256": sha256_file(xml),
            "logPath": str(log), "logSha256": sha256_file(log)})
        self.store.save()
        xml.write_text("<tampered/>")
        report = load_and_verify(self.path)
        self.assertTrue(any("hash mismatch" in p
                            for p in report["problems"]))
        self.assertIn("a", report["pending"])

    # 83
    def test_partial_xml_suite_pending(self):
        self.store.suite("a").update({"status": "RUNNING",
                                      "pid": 2_000_000_021})
        self.store.save()
        report = load_and_verify(self.path)
        self.assertIn("a", report["pending"])

    # 84
    def test_terminal_phase_rejected(self):
        self.store.data["phase"] = RunPhase.COMPLETED.value
        self.store.save()
        report = load_and_verify(self.path)
        self.assertTrue(any("terminal phase" in p
                            for p in report["problems"]))

    def test_state_corrupt_rejected(self):
        self.path.write_text("{not json")
        with self.assertRaises(ResumeError):
            load_and_verify(self.path)

    def test_missing_state(self):
        with self.assertRaises(ResumeError):
            load_and_verify(self.dir / "none.json")

    def test_phase_history(self):
        self.store.transition(RunPhase.VALIDATED, "t1")
        self.store.transition(RunPhase.LOCKED, "t2")
        hist = self.store.data["phaseHistory"]
        self.assertEqual([h["phase"] for h in hist],
                         ["VALIDATED", "LOCKED"])

    def test_running_suite_live_pid(self):
        from tools.unity_test_orchestrator.locking import pid_start_time
        self.store.suite("a").update({
            "status": "RUNNING", "pid": os.getpid(),
            "processStart": "2026-09-22T12:00:00.000Z",
            "processStartPs": pid_start_time(os.getpid())})
        self.store.save()
        report = load_and_verify(self.path)
        self.assertTrue(report["liveProcesses"])
        self.assertIn("a", report["pending"])

    def test_running_suite_iso_start_not_live(self):
        # Regression (QA-1 D2): ISO processStart must never satisfy the
        # liveness check — only the `ps lstart` snapshot does.
        self.store.suite("a").update({
            "status": "RUNNING", "pid": os.getpid(),
            "processStart": "2026-09-22T12:00:00.000Z"})
        self.store.save()
        report = load_and_verify(self.path)
        self.assertEqual(report["liveProcesses"], [])
        self.assertIn("a", report["pending"])

    def test_running_suite_pid_reused_not_live(self):
        from tools.unity_test_orchestrator.locking import pid_start_time
        # Live pid but WRONG recorded start → PID was recycled → not ours.
        self.store.suite("a").update({
            "status": "RUNNING", "pid": os.getpid(),
            "processStart": "x",
            "processStartPs": "Thu Jan  1 00:00:00 1970"})
        self.store.save()
        report = load_and_verify(self.path)
        self.assertEqual(report["liveProcesses"], [])
        self.assertIn("a", report["pending"])


class Evidence(unittest.TestCase):
    def setUp(self):
        self.dir = pathlib.Path(tempfile.mkdtemp(prefix="uto-evi-"))

    # 85
    def test_manifest_deterministic(self):
        write_json(self.dir / "a.json", {"b": 1, "a": 2})
        m1 = write_manifest(self.dir)
        m2 = write_manifest(self.dir)
        self.assertEqual(m1["files"], m2["files"])
        self.assertIn("a.json", m1["files"])

    # 86
    def test_verify_clean(self):
        write_json(self.dir / "a.json", {"x": 1})
        (self.dir / "sub").mkdir()
        (self.dir / "sub" / "b.txt").write_text("hi")
        write_manifest(self.dir)
        report = verify_evidence(self.dir)
        self.assertTrue(report["ok"])
        self.assertEqual(report["fileCount"], 2)

    # 87
    def test_verify_detects_tamper(self):
        write_json(self.dir / "a.json", {"x": 1})
        write_manifest(self.dir)
        (self.dir / "a.json").write_text('{"x": 999}')
        report = verify_evidence(self.dir)
        self.assertFalse(report["ok"])
        self.assertTrue(any("hash mismatch" in p
                            for p in report["problems"]))

    def test_verify_detects_unmanifested(self):
        write_json(self.dir / "a.json", {"x": 1})
        write_manifest(self.dir)
        (self.dir / "extra.txt").write_text("sneaky")
        report = verify_evidence(self.dir)
        self.assertFalse(report["ok"])
        self.assertTrue(any("unmanifested" in p
                            for p in report["problems"]))

    def test_verify_detects_missing(self):
        write_json(self.dir / "a.json", {"x": 1})
        write_json(self.dir / "b.json", {"y": 2})
        write_manifest(self.dir)
        (self.dir / "b.json").unlink()
        report = verify_evidence(self.dir)
        self.assertFalse(report["ok"])
        self.assertTrue(any("missing file" in p
                            for p in report["problems"]))

    def test_verify_missing_manifest(self):
        with self.assertRaises(VerifyError):
            verify_evidence(self.dir)

    def test_manifest_excludes_itself(self):
        write_json(self.dir / "a.json", {"x": 1})
        m = write_manifest(self.dir)
        self.assertNotIn(MANIFEST_NAME, m["files"])

    def test_sha256_streaming(self):
        big = self.dir / "big.bin"
        chunk = b"x" * (1 << 20)
        with open(big, "wb") as fh:
            for _ in range(8):
                fh.write(chunk)
        import hashlib
        self.assertEqual(sha256_file(big),
                         hashlib.sha256(chunk * 8).hexdigest())


if __name__ == "__main__":
    unittest.main()
