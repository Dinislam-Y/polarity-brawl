"""Process supervisor matrix (spec §28 items 29-40)."""
import os
import pathlib
import signal
import subprocess
import tempfile
import time
import unittest

import helpers
from tools.unity_test_orchestrator.locking import pid_alive
from tools.unity_test_orchestrator.models import TerminationReason
from tools.unity_test_orchestrator.process_supervisor import (
    SubprocessSupervisor, process_group_members, read_tail)

FAKE = helpers.FAKE_UNITY


class Supervisor(unittest.TestCase):
    def setUp(self):
        self.dir = pathlib.Path(tempfile.mkdtemp(prefix="uto-sup-"))
        self.sup = SubprocessSupervisor(term_grace=2.0)
        helpers.fake_unity_executable()

    def _launch(self, mode):
        env = helpers.python_env({"FAKE_UNITY_MODE": mode})
        log = self.dir / f"{mode}.log"
        out = self.dir / f"{mode}.stdout"
        argv = [str(FAKE), "-batchmode", "-logFile", str(log)]
        proc, rec = self.sup.launch(argv, cwd=self.dir, env=env,
                                    stdout_path=out)
        rec._stdout_path = str(out)
        return proc, rec, log

    # 29
    def test_pass_process(self):
        proc, rec, log = self._launch("pass")
        rec = self.sup.monitor(proc, rec, log, wall_timeout=10)
        self.assertEqual(rec.exit_code, 0)
        self.assertEqual(rec.termination_reason, TerminationReason.EXITED.value)
        self.assertTrue(rec.start_utc and rec.end_utc)

    # 30
    def test_nonzero_exit(self):
        proc, rec, log = self._launch("exit3")
        rec = self.sup.monitor(proc, rec, log, wall_timeout=10)
        self.assertEqual(rec.exit_code, 3)

    # 31
    def test_wall_timeout(self):
        proc, rec, log = self._launch("hang")
        rec = self.sup.monitor(proc, rec, log, wall_timeout=0.6)
        self.assertEqual(rec.termination_reason,
                         TerminationReason.WALL_TIMEOUT.value)
        self.assertFalse(pid_alive(rec.pid))

    # 32
    def test_silence_timeout(self):
        proc, rec, log = self._launch("silent-hang")
        rec = self.sup.monitor(proc, rec, log, wall_timeout=30,
                               silence_timeout=1.0)
        self.assertEqual(rec.termination_reason,
                         TerminationReason.SILENCE_TIMEOUT.value)

    # 33
    def test_owned_child_terminated_with_group(self):
        proc, rec, log = self._launch("spawn-child")
        # wait until child pid printed
        child_pid = None
        for _ in range(50):
            if log.exists():
                for line in log.read_text().splitlines():
                    if line.startswith("child="):
                        child_pid = int(line.split("=")[1])
            if child_pid:
                break
            time.sleep(0.1)
        self.assertIsNotNone(child_pid)
        self.assertTrue(pid_alive(child_pid))
        rec = self.sup.monitor(proc, rec, log, wall_timeout=0.8)
        self.assertEqual(rec.termination_reason,
                         TerminationReason.WALL_TIMEOUT.value)
        time.sleep(0.3)
        self.assertFalse(pid_alive(child_pid),
                         "spawned child survived owned-group kill")

    # QA-1 D1: leader exits on SIGTERM, grandchild ignores it — the group
    # must still get SIGKILL; liveness is probed on the group, not the
    # leader's exit status.
    def test_stubborn_grandchild_killed_after_leader_exit(self):
        proc, rec, log = self._launch("spawn-stubborn-child")
        child_pid = None
        for _ in range(50):
            if log.exists():
                for line in log.read_text().splitlines():
                    if line.startswith("child="):
                        child_pid = int(line.split("=")[1])
            if child_pid:
                break
            time.sleep(0.1)
        self.assertIsNotNone(child_pid)
        rec = self.sup.monitor(proc, rec, log, wall_timeout=0.8)
        self.assertEqual(rec.termination_reason,
                         TerminationReason.WALL_TIMEOUT.value)
        # settle loop (≤1s) + SIGKILL must have reaped the SIGTERM-ignoring
        # grandchild
        deadline = time.time() + 3.0
        while pid_alive(child_pid) and time.time() < deadline:
            time.sleep(0.1)
        self.assertFalse(pid_alive(child_pid),
                         "SIGTERM-ignoring grandchild survived group kill")

    # QA-1 F3/F8: leader already dead when termination starts — the
    # orphaned group is still settled, TERM'd, and KILLed on liveness.
    def test_leader_dead_on_entry_group_reaped(self):
        import sys
        # leader spawns a SIGTERM-ignoring child in the same session,
        # then exits — group stays alive under a dead leader.
        argv = ["sh", "-c",
                f"{sys.executable} -c 'import signal,time;"
                " signal.signal(signal.SIGTERM, signal.SIG_IGN);"
                " time.sleep(300)' & exit 0"]
        proc, rec = self.sup.launch(argv, cwd=self.dir)
        proc.wait(timeout=10)
        self.assertIsNotNone(proc.poll())  # leader is dead
        self.assertTrue(self.sup._group_alive(rec.pgid))
        self.sup._terminate_owned(proc, rec, TerminationReason.WALL_TIMEOUT,
                                  None)
        deadline = time.time() + 5.0
        while self.sup._group_alive(rec.pgid) and time.time() < deadline:
            time.sleep(0.1)
        self.assertFalse(self.sup._group_alive(rec.pgid),
                         "orphaned group survived leader-dead termination")

    # 34
    def test_foreign_process_untouched(self):
        foreign = subprocess.Popen(["sleep", "30"], start_new_session=True)
        try:
            proc, rec, log = self._launch("hang")
            rec = self.sup.monitor(proc, rec, log, wall_timeout=0.6)
            self.assertTrue(pid_alive(foreign.pid),
                            "foreign sleep killed by owned-group timeout")
        finally:
            foreign.terminate()
            foreign.wait(timeout=5)

    # 35
    def test_crash_signal(self):
        proc, rec, log = self._launch("crash")
        rec = self.sup.monitor(proc, rec, log, wall_timeout=10)
        self.assertIsInstance(rec.exit_code, int)
        self.assertLess(rec.exit_code, 0)  # terminated by signal

    # 36
    def test_process_exits_before_output(self):
        proc, rec, log = self._launch("exit-fast")
        rec = self.sup.monitor(proc, rec, log, wall_timeout=10)
        self.assertEqual(rec.exit_code, 0)

    # 37
    def test_graceful_sigterm(self):
        proc, rec, log = self._launch("termable")
        rec = self.sup.monitor(proc, rec, log, wall_timeout=0.6)
        self.assertEqual(rec.termination_reason,
                         TerminationReason.WALL_TIMEOUT.value)
        self.assertEqual(rec.exit_code, 0)  # exited on SIGTERM, no SIGKILL
        self.assertFalse(pid_alive(rec.pid))

    # 38
    def test_sigkill_fallback(self):
        proc, rec, log = self._launch("ignore-term")
        rec = self.sup.monitor(proc, rec, log, wall_timeout=0.6)
        self.assertEqual(rec.termination_reason,
                         TerminationReason.WALL_TIMEOUT.value)
        self.assertFalse(pid_alive(rec.pid))

    # 39
    def test_cancellation(self):
        flag = {"stop": False}
        proc, rec, log = self._launch("hang")

        def stopper():
            return flag["stop"]

        flag["stop"] = True
        rec = self.sup.monitor(proc, rec, log, wall_timeout=60,
                               cancel_checker=stopper)
        self.assertEqual(rec.termination_reason,
                         TerminationReason.CANCELLED.value)

    # 40
    def test_process_lost(self):
        class FakeProc:
            pid = 2_000_000_010

            def poll(self):
                return None

            def wait(self, timeout=None):
                return None

        rec_out = type("R", (), {})()
        from tools.unity_test_orchestrator.process_supervisor import (
            ProcessRecord)
        record = ProcessRecord(pid=2_000_000_010, pgid=-1)
        rec = self.sup.monitor(FakeProc(), record, self.dir / "none.log",
                               wall_timeout=30)
        self.assertEqual(rec.termination_reason,
                         TerminationReason.PROCESS_LOST.value)

    def test_read_tail_bounded(self):
        p = self.dir / "big.log"
        with open(p, "w") as fh:
            for i in range(5000):
                fh.write(f"line {i} " + "x" * 100 + "\n")
        tail = read_tail(p, max_bytes=4096, max_lines=10)
        self.assertEqual(len(tail), 10)
        self.assertIn("line 4999", tail[-1])

    def test_process_group_members(self):
        members = process_group_members(os.getpgrp())
        self.assertIn(os.getpid(), members)


if __name__ == "__main__":
    unittest.main()
