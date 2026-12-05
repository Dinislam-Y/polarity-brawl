"""End-to-end CLI + 18-scenario fault matrix driven by fake_unity.

Every scenario runs the real orchestrator (Runner/cli.main) against a real
git repo and the fake Unity executable — never the real editor.
"""
import json
import os
import pathlib
import shutil
import subprocess
import tempfile
import threading
import time
import unittest

import helpers
from tools.unity_test_orchestrator import cli
from tools.unity_test_orchestrator.locking import (FileLock, LockConflict,
                                                 pid_alive, pid_start_time)
from tools.unity_test_orchestrator.verify import verify_evidence


class E2E(unittest.TestCase):
    def setUp(self):
        self.repo = helpers.make_repo()
        self.out = pathlib.Path(tempfile.mkdtemp(prefix="uto-out-"))
        self.test_root = pathlib.Path(tempfile.mkdtemp(prefix="uto-tr-"))
        self.addCleanup(shutil.rmtree, self.repo, True)
        self.addCleanup(shutil.rmtree, self.out, True)
        self.addCleanup(shutil.rmtree, self.test_root, True)
        self.fake = helpers.fake_unity_executable()
        self.plan = helpers.write_plan(self.out / "plan.json")
        self._env_patch = {}

    def tearDown(self):
        for key in list(self._env_patch):
            os.environ.pop(key, None)

    def _env(self, **kw):
        for k, v in kw.items():
            os.environ[k] = v
            self._env_patch[k] = v

    def _run(self, *extra, differential=False, base=None):
        argv = ["differential" if differential else "run",
                "--repo", str(self.repo), "--plan", str(self.plan),
                "--candidate", "HEAD", "--output", str(self.out / "run"),
                "--test-root", str(self.test_root),
                "--unity-binary", self.fake]
        if differential:
            argv += ["--base", base or "HEAD~1"]
        argv += list(extra)
        return cli.main(argv)

    def _suite_result(self, run_dir, key="candidate-s1"):
        p = run_dir / "suites" / key / "result.json"
        return json.loads(p.read_text())

    def _summary(self, run_dir):
        return json.loads((run_dir / "summary.json").read_text())

    # ---- matrix 1: exit 0, XML missing --------------------------------
    def test_m1_no_xml_exit0(self):
        self._env(FAKE_UNITY_MODE="no-xml")
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_INFRA)
        r = self._suite_result(self.out / "run")
        self.assertEqual(r["status"], "NO_XML")

    # ---- matrix 2: XML passed, total 0 ---------------------------------
    def test_m2_zero_tests(self):
        self._env(FAKE_UNITY_MODE="zero")
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_TEST_FAILURE)
        r = self._suite_result(self.out / "run")
        self.assertEqual(r["status"], "ZERO_TESTS")
        self.assertEqual(r["totals"]["total"], 0)

    # ---- matrix 3: stale XML from earlier run --------------------------
    def test_m3_stale_xml(self):
        self._env(FAKE_UNITY_MODE="stale")
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_INFRA)
        r = self._suite_result(self.out / "run")
        self.assertEqual(r["status"], "STALE_XML")

    # ---- matrix 4: hang with active child ------------------------------
    def test_m4_hang_child_killed(self):
        self._env(FAKE_UNITY_MODE="spawn-child")
        plan = helpers.write_plan(self.out / "plan-hang.json",
                                  timeoutSeconds=1.5,
                                  silenceTimeoutSeconds=30)
        self.plan = plan
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_TIMEOUT_CRASH)
        r = self._suite_result(self.out / "run")
        self.assertEqual(r["status"], "TIMEOUT")
        proc = json.loads((self.out / "run" / "suites" / "candidate-s1"
                           / "process.json").read_text())
        self.assertEqual(proc["terminationReason"], "WALL_TIMEOUT")
        log = (self.out / "run" / "suites" / "candidate-s1"
               / "unity.log").read_text()
        child_pid = None
        for line in log.splitlines():
            if line.startswith("child="):
                child_pid = int(line.split("=")[1])
        self.assertIsNotNone(child_pid)
        time.sleep(0.3)
        self.assertFalse(pid_alive(child_pid),
                         "spawned child survived group kill")

    # ---- matrix 5: silent hang ------------------------------------------
    def test_m5_silent_hang(self):
        self._env(FAKE_UNITY_MODE="silent-hang")
        self.plan = helpers.write_plan(self.out / "plan-sh.json",
                                       timeoutSeconds=30,
                                       silenceTimeoutSeconds=1.0)
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_TIMEOUT_CRASH)
        r = self._suite_result(self.out / "run")
        self.assertEqual(r["status"], "SILENCE_TIMEOUT")

    # ---- matrix 6: crash -------------------------------------------------
    def test_m6_crash(self):
        self._env(FAKE_UNITY_MODE="crash")
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_TIMEOUT_CRASH)
        r = self._suite_result(self.out / "run")
        self.assertEqual(r["status"], "UNITY_CRASH")

    # ---- matrix 7: compile error before tests -----------------------------
    def test_m7_compile_error(self):
        self._env(FAKE_UNITY_MODE="compile-error")
        code = self._run()  # compile check enabled
        self.assertEqual(code, cli.EXIT_INFRA)
        summary = self._summary(self.out / "run")
        self.assertEqual(summary["verdict"], "COMPILE_FAILURE")
        r = self._suite_result(self.out / "run")
        self.assertEqual(r["status"], "COMPILE_FAILURE")

    # ---- matrix 8: malformed / truncated XML -------------------------------
    def test_m8_malformed_xml(self):
        for mode in ("malformed", "truncate"):
            self._env(FAKE_UNITY_MODE=mode)
            self.plan = helpers.write_plan(self.out / f"plan-{mode}.json")
            out = self.out / f"run-{mode}"
            argv = ["run", "--repo", str(self.repo), "--plan", str(self.plan),
                    "--candidate", "HEAD", "--output", str(out),
                    "--test-root", str(self.test_root),
                    "--unity-binary", self.fake, "--no-compile-check"]
            code = cli.main(argv)
            self.assertEqual(code, cli.EXIT_INFRA, mode)
            r = self._suite_result(out)
            self.assertEqual(r["status"], "MALFORMED_XML", mode)

    # ---- matrix 9: candidate adds warning, failures unchanged ----------------
    def test_m9_new_warning_persistent_failure(self):
        self._env(FAKE_UNITY_MODE_BASE="fail",
                  FAKE_UNITY_MODE_CANDIDATE="fail-warn")
        code = self._run("--no-compile-check", differential=True)
        self.assertEqual(code, cli.EXIT_TEST_FAILURE)
        diff = json.loads((self.out / "run" / "differential"
                           / "result.json").read_text())
        kinds = {e["classification"] for e in diff["entries"]}
        self.assertIn("NEW_WARNING", kinds)
        self.assertIn("PERSISTENT_FAILURE", kinds)
        self.assertFalse(diff["regressionDetected"])
        self.assertTrue(diff["unresolvedFailures"])

    # ---- matrix 10: base and candidate share the failure ----------------------
    def test_m10_same_failure_no_regression(self):
        self._env(FAKE_UNITY_MODE="fail")
        code = self._run("--no-compile-check", differential=True)
        self.assertEqual(code, cli.EXIT_TEST_FAILURE)
        diff = json.loads((self.out / "run" / "differential"
                           / "result.json").read_text())
        kinds = {e["classification"] for e in diff["entries"]}
        self.assertIn("PERSISTENT_FAILURE", kinds)
        self.assertFalse(diff["regressionDetected"])
        summary = self._summary(self.out / "run")
        self.assertNotEqual(summary["verdict"], "PASS")

    # ---- matrix 11: filter executes zero tests ---------------------------------
    def test_m11_zero_filter(self):
        self._env(FAKE_UNITY_MODE="zero")
        code = self._run("--no-compile-check", differential=True)
        self.assertEqual(code, cli.EXIT_TEST_FAILURE)
        r = self._suite_result(self.out / "run", "candidate-s1")
        self.assertEqual(r["status"], "ZERO_TESTS")

    # ---- matrix 12: resume after interruption ----------------------------------
    def test_m12_resume_after_interrupt(self):
        self._env(FAKE_UNITY_MODE="pass")
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_OK)
        state = self.out / "run" / "state.json"
        self.assertTrue(state.exists())
        # Resume on a completed run reports terminal-phase problem.
        code = cli.main(["resume", "--state", str(state)])
        self.assertEqual(code, cli.EXIT_INFRA)

    def test_m12b_resume_skips_completed(self):
        from tools.unity_test_orchestrator.state import JsonStateStore
        state = self.out / "fake-state.json"
        store = JsonStateStore(state)
        xml = self.out / "r.xml"
        xml.write_text("<x/>")
        log = self.out / "u.log"
        log.write_text("l\n")
        from tools.unity_test_orchestrator.evidence import sha256_file
        store.suite("candidate-s1").update({
            "status": "PASS", "xmlPath": str(xml),
            "xmlSha256": sha256_file(xml), "logPath": str(log),
            "logSha256": sha256_file(log)})
        store.suite("candidate-s2").update({"status": "RUNNING",
                                            "pid": 2_000_000_030})
        store.save()
        code = cli.main(["resume", "--state", str(state)])
        self.assertEqual(code, cli.EXIT_OK)

    # ---- matrix 13: tamper detection --------------------------------------------
    def test_m13_tamper_detection(self):
        self._env(FAKE_UNITY_MODE="pass")
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_OK)
        run = self.out / "run"
        report = verify_evidence(run)
        self.assertTrue(report["ok"])
        target = run / "summary.json"
        target.write_text('{"tampered": true}')
        report = verify_evidence(run)
        self.assertFalse(report["ok"])
        code = cli.main(["verify", "--evidence", str(run)])
        self.assertEqual(code, cli.EXIT_VERIFY_FAIL)

    # ---- matrix 14: dirty disposable inventory ----------------------------------
    def test_m14_dirty_inventory(self):
        self._env(FAKE_UNITY_MODE="dirty")
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_OK)
        summary = self._summary(self.out / "run")
        inv = summary["workspaceInventories"]
        self.assertIn("candidate", inv)
        self.assertIn("unity-generated.txt",
                      inv["candidate"]["statusPorcelain"])

    # ---- matrix 15: exact-SHA mismatch --------------------------------------------
    def test_m15_bad_revision(self):
        self._env(FAKE_UNITY_MODE="pass")
        argv = ["run", "--repo", str(self.repo), "--plan", str(self.plan),
                "--candidate", "no-such-ref", "--output", str(self.out / "r"),
                "--test-root", str(self.test_root),
                "--unity-binary", self.fake, "--no-compile-check"]
        code = cli.main(argv)
        self.assertEqual(code, cli.EXIT_INFRA)

    # ---- matrix 16: foreign process safety -----------------------------------------
    def test_m16_foreign_process_untouched(self):
        foreign = subprocess.Popen(["sleep", "30"], start_new_session=True)
        try:
            self._env(FAKE_UNITY_MODE="pass")
            code = self._run("--no-compile-check")
            self.assertEqual(code, cli.EXIT_OK)
            self.assertTrue(pid_alive(foreign.pid))
        finally:
            foreign.terminate()
            foreign.wait(timeout=5)

    # ---- matrix 17: build flag rejection --------------------------------------------
    def test_m17_build_flag_rejected(self):
        bad = self.out / "plan-bad.json"
        helpers.write_plan(bad, filter="A.B -buildTarget OSX")
        code = cli.main(["plan", "validate", "--plan", str(bad)])
        self.assertEqual(code, cli.EXIT_BAD_PLAN)

    # ---- matrix 18: cleanup ownership -----------------------------------------------
    def test_m18_cleanup_only_owned(self):
        self._env(FAKE_UNITY_MODE="pass")
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_OK)
        state = json.loads((self.out / "run" / "state.json").read_text())
        # state workspaces were already removed by finalize
        for wt in state["workspaces"].values():
            self.assertFalse(pathlib.Path(wt).exists())
        # cleanup on already-clean state is a no-op success
        code = cli.main(["cleanup", "--state",
                         str(self.out / "run" / "state.json")])
        self.assertEqual(code, cli.EXIT_OK)
        # a foreign worktree injected into state is refused and survives
        foreign = pathlib.Path(tempfile.mkdtemp(prefix="uto-foreign-"))
        foreign_wt = foreign / "wt"
        helpers.git(self.repo, "worktree", "add", "--detach",
                    str(foreign_wt), "HEAD")
        self.addCleanup(shutil.rmtree, foreign, True)
        self.addCleanup(lambda: helpers.git(
            self.repo, "worktree", "remove", "--force", str(foreign_wt))
            if foreign_wt.exists() else None)
        state["workspaces"]["evil"] = str(foreign_wt)
        foreign_state = self.out / "evil-state.json"
        foreign_state.write_text(json.dumps(state))
        code = cli.main(["cleanup", "--state", str(foreign_state)])
        self.assertEqual(code, cli.EXIT_INFRA)
        self.assertTrue(foreign_wt.exists(),
                        "foreign worktree must survive refused cleanup")

    # ---- happy path -------------------------------------------------------------
    def test_pass_run(self):
        self._env(FAKE_UNITY_MODE="pass")
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_OK)
        summary = self._summary(self.out / "run")
        self.assertEqual(summary["verdict"], "PASS")
        self.assertFalse(summary["playerBuild"])
        r = self._suite_result(self.out / "run")
        self.assertEqual(r["status"], "PASS")
        self.assertEqual(r["totals"]["total"], 3)
        # process + command receipts exist
        sdir = self.out / "run" / "suites" / "candidate-s1"
        self.assertTrue((sdir / "command.json").exists())
        self.assertTrue((sdir / "process.json").exists())
        proc = json.loads((sdir / "process.json").read_text())
        self.assertGreater(proc["pgid"], 0)
        # manifest verifies
        self.assertTrue(verify_evidence(self.out / "run")["ok"])
        # lock released
        lock = FileLock.default_path(self.repo, "UnityProject")
        self.assertFalse(lock.exists())

    def test_fail_run_exit2(self):
        self._env(FAKE_UNITY_MODE="fail")
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_TEST_FAILURE)
        r = self._suite_result(self.out / "run")
        self.assertEqual(r["status"], "TEST_FAILURE")
        self.assertEqual(r["testCases"][1]["failureMessage"],
                         "expected true")

    def test_retry_visible_and_passes(self):
        flake = self.out / "flake-counter"
        self._env(FAKE_UNITY_MODE="flaky",
                  FAKE_UNITY_FLAKE_FILE=str(flake))
        self.plan = helpers.write_plan(self.out / "plan-retry.json",
                                       maxRetries=1)
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_OK)
        r = self._suite_result(self.out / "run")
        self.assertEqual(r["status"], "PASS")
        self.assertTrue(r["retried"])
        self.assertEqual(len(r["attempts"]), 2)
        self.assertEqual(r["attempts"][0]["status"], "TEST_FAILURE")
        self.assertIn("RETRY_PASSED", r["detail"])

    def test_late_xml_accepted_when_fresh(self):
        self._env(FAKE_UNITY_MODE="late-xml")
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_OK)

    def test_differential_clean_pass(self):
        self._env(FAKE_UNITY_MODE="pass")
        code = self._run("--no-compile-check", differential=True)
        self.assertEqual(code, cli.EXIT_OK)
        diff = json.loads((self.out / "run" / "differential"
                           / "result.json").read_text())
        self.assertFalse(diff["regressionDetected"])
        self.assertTrue(diff["zeroNewFailureDelta"])

    def test_differential_new_failure_exit7(self):
        self._env(FAKE_UNITY_MODE_BASE="pass",
                  FAKE_UNITY_MODE_CANDIDATE="fail")
        code = self._run("--no-compile-check", differential=True)
        self.assertEqual(code, cli.EXIT_REGRESSION)
        diff = json.loads((self.out / "run" / "differential"
                           / "result.json").read_text())
        self.assertTrue(diff["regressionDetected"])

    def test_lock_conflict_exit8(self):
        self._env(FAKE_UNITY_MODE="pass")
        lock = FileLock(FileLock.default_path(self.repo, "UnityProject"))
        lock.acquire("other-run", self.repo, "UnityProject")
        try:
            code = self._run("--no-compile-check")
            self.assertEqual(code, cli.EXIT_LOCK)
        finally:
            lock.release()

    def test_nonrequired_suite_does_not_fail_run(self):
        # required=false exploratory suite may classify ZERO_TESTS while the
        # run still exits 0 (spec: "0 = all required suites passed").
        plan_path = self.out / "plan-nonreq.json"
        plan_path.write_text(json.dumps({
            "schemaVersion": 1, "project": "UnityProject",
            "unity": {"versionFromProject": True},
            "suites": [
                {"id": "probe", "platform": "EditMode",
                 "filter": "Fake.Zero", "graphics": False,
                 "timeoutSeconds": 30, "silenceTimeoutSeconds": 10,
                 "minimumTestCount": 1, "required": False,
                 "processIsolation": "suite"}]}))
        self._env(FAKE_UNITY_MODE="zero")
        self.plan = plan_path
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_OK)
        r = self._suite_result(self.out / "run", "candidate-probe")
        self.assertEqual(r["status"], "ZERO_TESTS")

    def test_compile_check_pass_then_suite(self):
        # Compile check ON (default): fake exits 0 with a clean compile log,
        # then the real suite runs. Exercises the -quit preflight path and
        # verifies -projectPath targets <worktree>/UnityProject.
        self._env(FAKE_UNITY_MODE="pass")
        code = self._run()  # no --no-compile-check
        self.assertEqual(code, cli.EXIT_OK)
        clog = self.out / "run" / "compile-candidate.log"
        self.assertTrue(clog.exists())
        self.assertIn("mode=pass", clog.read_text())
        r = self._suite_result(self.out / "run")
        self.assertEqual(r["status"], "PASS")

    def test_plan_validate_ok(self):
        code = cli.main(["plan", "validate", "--plan", str(self.plan)])
        self.assertEqual(code, cli.EXIT_OK)

    def test_dry_run(self):
        code = cli.main(["dry-run", "--repo", str(self.repo),
                         "--plan", str(self.plan)])
        self.assertEqual(code, cli.EXIT_OK)

    # ---- QA-1 D4/D5/D13: real cancel → CANCELLED verdict, exit 4, no retry
    def _cancel_after(self, delay=1.5):
        def _flip():
            time.sleep(delay)
            cli._CANCELLED["flag"] = True
        t = threading.Thread(target=_flip, daemon=True)
        t.start()
        return t

    def test_cancel_mid_suite_is_cancelled(self):
        self._env(FAKE_UNITY_MODE="hang")
        self.plan = helpers.write_plan(
            self.out / "plan-cancel.json", timeoutSeconds=120,
            silenceTimeoutSeconds=60, maxRetries=2)
        try:
            self._cancel_after()
            code = self._run("--no-compile-check")
        finally:
            cli._CANCELLED["flag"] = False
        self.assertEqual(code, cli.EXIT_TIMEOUT_CRASH)
        summary = self._summary(self.out / "run")
        self.assertEqual(summary["verdict"], "CANCELLED")
        r = self._suite_result(self.out / "run")
        self.assertEqual(r["status"], "CANCELLED")
        # QA-1 D5: a cancelled attempt must never spawn another Unity —
        # exactly one attempt recorded despite maxRetries=2.
        self.assertEqual(len(r["attempts"]), 1)

    def test_cancel_during_compile_check_is_cancelled(self):
        self._env(FAKE_UNITY_MODE="hang")
        self.plan = helpers.write_plan(
            self.out / "plan-ccancel.json", timeoutSeconds=120,
            silenceTimeoutSeconds=60)
        try:
            self._cancel_after()
            code = self._run()  # compile check enabled
        finally:
            cli._CANCELLED["flag"] = False
        self.assertEqual(code, cli.EXIT_TIMEOUT_CRASH)
        summary = self._summary(self.out / "run")
        self.assertEqual(summary["verdict"], "CANCELLED")

    # ---- QA-2 m11 / QA-1 D12: all-optional compile failure is not exit 0
    def test_compile_failure_all_optional_is_infra(self):
        plan_path = self.out / "plan-opt.json"
        plan_path.write_text(json.dumps({
            "schemaVersion": 1, "project": "UnityProject",
            "unity": {"versionFromProject": True},
            "suites": [
                {"id": "opt", "platform": "EditMode",
                 "filter": "Fake.Tests", "graphics": False,
                 "timeoutSeconds": 30, "silenceTimeoutSeconds": 10,
                 "minimumTestCount": 1, "required": False,
                 "processIsolation": "suite"}]}))
        self.plan = plan_path
        self._env(FAKE_UNITY_MODE="compile-error")
        code = self._run()
        self.assertEqual(code, cli.EXIT_INFRA)
        summary = self._summary(self.out / "run")
        self.assertEqual(summary["verdict"], "COMPILE_FAILURE")

    # ---- QA-3 B1: forged state must not delete foreign worktrees
    def test_cleanup_forged_state_refused(self):
        # A foreign worktree of this repo NOT under a uto-run namespace —
        # the classic B1 repro: attacker writes testRoot/runId/workspaces.
        foreign = pathlib.Path(tempfile.mkdtemp(prefix="foreign-root-"))
        self.addCleanup(shutil.rmtree, foreign, True)
        foreign_wt = foreign / "wt"
        helpers.git(self.repo, "worktree", "add", "--detach",
                    str(foreign_wt), "HEAD")
        self.addCleanup(lambda: helpers.git(
            self.repo, "worktree", "remove", "--force", str(foreign_wt))
            if foreign_wt.exists() else None)
        for run_id in ("uto-20260101T000000Z-abcdef", "uto-forged"):
            state = {
                "runId": run_id, "testRoot": str(foreign),
                "repo": str(self.repo.resolve()), "project": "UnityProject",
                "outputDir": str(self.out),
                "workspaces": {"wt": str(foreign_wt)},
                "phase": "FAILED", "suites": {},
            }
            sp = self.out / f"forged-{run_id}.json"
            sp.write_text(json.dumps(state))
            code = cli.main(["cleanup", "--state", str(sp)])
            self.assertEqual(code, cli.EXIT_INFRA, run_id)
            self.assertTrue(foreign_wt.exists(),
                            f"foreign worktree deleted via {run_id}")
        # A runId that is not the orchestrator's strict shape is refused
        # before any path is even considered.
        state = {"runId": "polarity_brawl", "testRoot": str(foreign),
                 "workspaces": {"wt": str(foreign_wt)}}
        sp = self.out / "forged-badid.json"
        sp.write_text(json.dumps(state))
        code = cli.main(["cleanup", "--state", str(sp)])
        self.assertEqual(code, cli.EXIT_INFRA)
        self.assertTrue(foreign_wt.exists())

    def test_cleanup_removes_own_shaped_worktree(self):
        # Positive control: a worktree inside the recorded run namespace
        # bound to the recorded repo IS removed.
        self._env(FAKE_UNITY_MODE="pass")
        code = self._run("--no-compile-check", "--keep-workspaces")
        self.assertEqual(code, cli.EXIT_OK)
        state = json.loads((self.out / "run" / "state.json").read_text())
        wt = pathlib.Path(state["workspaces"]["candidate"])
        self.assertTrue(wt.exists())
        code = cli.main(["cleanup", "--state",
                         str(self.out / "run" / "state.json")])
        self.assertEqual(code, cli.EXIT_OK)
        self.assertFalse(wt.exists())

    # ---- QA-3 B2: foreign lockPath in state is never unlinked
    def test_cleanup_never_unlinks_foreign_lockpath(self):
        foreign_json = self.out / "somebody.json"
        foreign_json.write_text('{"keep": "me"}')
        state = {"runId": "uto-20260101T000000Z-abcdef",
                 "testRoot": str(self.test_root),
                 "repo": str(self.repo.resolve()), "project": "UnityProject",
                 "outputDir": str(self.out),
                 "lockPath": str(foreign_json),
                 "workspaces": {}, "suites": {}, "phase": "FAILED"}
        sp = self.out / "forged-lock.json"
        sp.write_text(json.dumps(state))
        code = cli.main(["cleanup", "--state", str(sp)])
        self.assertEqual(code, cli.EXIT_OK)  # nothing owned → nothing done
        self.assertTrue(foreign_json.exists())
        self.assertEqual(foreign_json.read_text(), '{"keep": "me"}')

    # ---- QA-1 D12: output dir inside the tested repo is refused
    def test_output_inside_repo_refused(self):
        self._env(FAKE_UNITY_MODE="pass")
        argv = ["run", "--repo", str(self.repo), "--plan", str(self.plan),
                "--candidate", "HEAD",
                "--output", str(self.repo / "evidence-out"),
                "--test-root", str(self.test_root),
                "--unity-binary", self.fake, "--no-compile-check"]
        code = cli.main(argv)
        self.assertEqual(code, cli.EXIT_INFRA)
        self.assertFalse((self.repo / "evidence-out").exists(),
                         "evidence dir created inside repository")
        self.assertEqual(helpers.git(self.repo, "status", "--porcelain"),
                         "", "repo dirtied by refused run")

    # ---- QA-1 D2: resume must detect a live owned process
    def test_resume_detects_live_process(self):
        from tools.unity_test_orchestrator import resume as resume_mod
        from tools.unity_test_orchestrator.state import JsonStateStore
        sleeper = subprocess.Popen(["sleep", "30"], start_new_session=True)
        self.addCleanup(lambda: sleeper.poll() is None
                        and sleeper.terminate())
        try:
            state = self.out / "live-state.json"
            store = JsonStateStore(state)
            store.suite("candidate-s1").update({
                "status": "RUNNING", "pid": sleeper.pid,
                "processStartPs": pid_start_time(sleeper.pid)})
            store.save()
            report = resume_mod.load_and_verify(state)
            self.assertEqual(len(report["liveProcesses"]), 1)
            self.assertEqual(report["liveProcesses"][0]["pid"],
                             sleeper.pid)
            self.assertIn("candidate-s1", report["pending"])
            # --continue refuses while an owned process is alive
            code = cli.main(["resume", "--state", str(state),
                             "--continue"])
            self.assertEqual(code, cli.EXIT_INFRA)
            # a mismatched start-time proves nothing — pid reuse guard
            store2 = JsonStateStore(state)
            store2.suite("candidate-s1").update(
                {"processStartPs": "bogus start"})
            store2.save()
            report = resume_mod.load_and_verify(state)
            self.assertEqual(report["liveProcesses"], [])
            self.assertIn("candidate-s1", report["pending"])
        finally:
            if sleeper.poll() is None:
                sleeper.terminate()
                sleeper.wait(timeout=5)

    # ---- MM-15: resume --continue executes only pending suites
    def test_resume_continue_only_pending(self):
        self._env(FAKE_UNITY_MODE="pass")
        plan2 = self.out / "plan-2suites.json"
        plan2.write_text(json.dumps({
            "schemaVersion": 1, "project": "UnityProject",
            "unity": {"versionFromProject": True},
            "suites": [
                {"id": "s1", "platform": "EditMode",
                 "filter": "Fake.Tests", "graphics": False,
                 "timeoutSeconds": 30, "silenceTimeoutSeconds": 10,
                 "minimumTestCount": 1, "required": True,
                 "processIsolation": "suite"},
                {"id": "s2", "platform": "EditMode",
                 "filter": "Fake.Tests", "graphics": False,
                 "timeoutSeconds": 30, "silenceTimeoutSeconds": 10,
                 "minimumTestCount": 1, "required": True,
                 "processIsolation": "suite"}]}))
        self.plan = plan2
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_OK)
        state_p = self.out / "run" / "state.json"
        state = json.loads(state_p.read_text())
        # Simulate interruption mid-s2: RUNNING with a dead pid, run not
        # terminal. s1 stays PASS with intact recorded hashes.
        s1_proc = (self.out / "run" / "suites" / "candidate-s1"
                   / "process.json").read_text()
        state["phase"] = "RUNNING_SUITE"
        state["suites"]["candidate-s2"] = {
            "status": "RUNNING", "pid": 2_000_000_031,
            "processStartPs": ""}
        state_p.write_text(json.dumps(state))
        # Recorded unity.path is the fake binary — not a Hub path, so the
        # operator must re-authorize it explicitly.
        code = cli.main(["resume", "--state", str(state_p),
                         "--continue", "--unity-binary", self.fake])
        self.assertEqual(code, cli.EXIT_OK)
        r2 = self._suite_result(self.out / "run", "candidate-s2")
        self.assertEqual(r2["status"], "PASS")
        # s1 evidence untouched — never re-executed
        s1_proc_after = (self.out / "run" / "suites" / "candidate-s1"
                         / "process.json").read_text()
        self.assertEqual(s1_proc, s1_proc_after)
        summary = self._summary(self.out / "run")
        self.assertEqual(summary["verdict"], "PASS")
        self.assertEqual(summary["suites"]["candidate:s1"]["status"],
                         "PASS")
        self.assertTrue(verify_evidence(self.out / "run")["ok"])

    # ---- QA-2 M4 e2e: warning fingerprints gate the suite
    def test_unexpected_warning_e2e(self):
        self._env(FAKE_UNITY_MODE="warning")
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_TEST_FAILURE)
        r = self._suite_result(self.out / "run")
        self.assertEqual(r["status"], "TEST_FAILURE")
        self.assertIn("unexpected warning", r["detail"])

    def test_allowlisted_warning_e2e(self):
        from tools.unity_test_orchestrator.log_parser import normalize_line
        fp = normalize_line(
            "MissingReferenceException: The object of type 'X' has been "
            "destroyed")
        plan_path = self.out / "plan-warn.json"
        plan_path.write_text(json.dumps({
            "schemaVersion": 1, "project": "UnityProject",
            "unity": {"versionFromProject": True},
            "suites": [
                {"id": "s1", "platform": "EditMode",
                 "filter": "Fake.Tests", "graphics": False,
                 "timeoutSeconds": 30, "silenceTimeoutSeconds": 10,
                 "minimumTestCount": 1, "required": True,
                 "processIsolation": "suite",
                 "allowedWarnings": [fp]}]}))
        self.plan = plan_path
        self._env(FAKE_UNITY_MODE="warning")
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_OK)

    # ---- QA-2 retest N1/NEW-2: resume --continue on a killed run
    def test_resume_continue_with_leftover_worktree(self):
        self._env(FAKE_UNITY_MODE="pass")
        code = self._run("--no-compile-check", "--keep-workspaces")
        self.assertEqual(code, cli.EXIT_OK)
        state_p = self.out / "run" / "state.json"
        state = json.loads(state_p.read_text())
        # Simulate a run killed mid-suite: worktree still on disk, suite
        # RUNNING with dead pid, phase not terminal.
        wt = pathlib.Path(state["workspaces"]["candidate"])
        self.assertTrue(wt.exists())  # --keep-workspaces left it
        state["phase"] = "RUNNING_SUITE"
        state["suites"]["candidate-s1"] = {
            "status": "RUNNING", "pid": 2_000_000_033,
            "processStartPs": ""}
        state_p.write_text(json.dumps(state))
        code = cli.main(["resume", "--state", str(state_p),
                         "--continue", "--unity-binary", self.fake])
        self.assertEqual(code, cli.EXIT_OK)
        r = self._suite_result(self.out / "run")
        self.assertEqual(r["status"], "PASS")
        # leftover worktree was removed and recreated fresh at same SHA
        self.assertEqual(helpers.git(wt, "rev-parse", "HEAD"),
                         state["revisions"]["candidate"]["sha"])

    # ---- QA-3 N1: forged unity.path must not become an exec primitive
    def test_resume_continue_refuses_forged_binary(self):
        self._env(FAKE_UNITY_MODE="pass")
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_OK)
        state_p = self.out / "run" / "state.json"
        state = json.loads(state_p.read_text())
        # craft an attacker-chosen binary path into an interrupted-looking
        # state
        evil = self.out / "evil-bin"
        evil.write_text("#!/bin/sh\necho pwned\n")
        evil.chmod(0o755)
        state["phase"] = "RUNNING_SUITE"
        state["unity"]["path"] = str(evil)
        state["suites"]["candidate-s1"] = {
            "status": "RUNNING", "pid": 2_000_000_034,
            "processStartPs": ""}
        state_p.write_text(json.dumps(state))
        code = cli.main(["resume", "--state", str(state_p),
                         "--continue"])
        self.assertEqual(code, cli.EXIT_INFRA)

    # ---- QA-3 N4: tampered result.json must not launder into manifest
    def test_resume_continue_refuses_tampered_result(self):
        self._env(FAKE_UNITY_MODE="fail")
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_TEST_FAILURE)
        state_p = self.out / "run" / "state.json"
        state = json.loads(state_p.read_text())
        # forge PASS into result.json, keep hashes in state honest-looking
        res_p = (self.out / "run" / "suites" / "candidate-s1"
                 / "result.json")
        res = json.loads(res_p.read_text())
        res["status"] = "PASS"
        res_p.write_text(json.dumps(res))
        state["phase"] = "RUNNING_SUITE"
        state["suites"]["candidate-s2"] = {
            "status": "RUNNING", "pid": 2_000_000_035,
            "processStartPs": ""}
        state_p.write_text(json.dumps(state))
        code = cli.main(["resume", "--state", str(state_p)])
        self.assertEqual(code, cli.EXIT_INFRA)

    # ---- QA-2 N3/F-1: INFRA_MISMATCH must gate the differential
    def test_infra_mismatch_gates_differential(self):
        # candidate bumps ProjectVersion.txt → env diverges → exit 3,
        # never a clean PASS.
        pv = (self.repo / "UnityProject" / "ProjectSettings"
              / "ProjectVersion.txt")
        pv.write_text("m_EditorVersion: 6000.3.23f1\n")
        helpers.git(self.repo, "add", "-A")
        helpers.git(self.repo, "commit", "-qm", "bump version")
        self._env(FAKE_UNITY_MODE="pass")
        code = self._run("--no-compile-check", differential=True)
        self.assertEqual(code, cli.EXIT_INFRA)
        diff = json.loads((self.out / "run" / "differential"
                           / "result.json").read_text())
        self.assertTrue(diff["infraMismatch"])

    # ---- QA-2 F-3: deleting a failing test is not a clean pass
    def test_missing_failing_test_is_unresolved(self):
        from tools.unity_test_orchestrator.differential import (
            DifferentialEngine)
        from tools.unity_test_orchestrator.models import (
            RunStatus, SuiteResult, TestCaseResult)
        eng = DifferentialEngine()
        base = SuiteResult(suite_id="s", revision="b",
                           status=RunStatus.TEST_FAILURE,
                           test_cases=[TestCaseResult(
                               "T.A", "Failed", failure_message="boom")])
        cand = SuiteResult(suite_id="s", revision="c",
                           status=RunStatus.PASS, test_cases=[])
        d = eng.compare(base, cand, {}, {})
        kinds = {e.classification.value for e in d.entries}
        self.assertIn("MISSING_IN_CANDIDATE", kinds)
        self.assertTrue(d.unresolved_failures)

    # ---- QA-2 F-5: crash must outrank abort marker
    def test_crash_outranks_abort_marker(self):
        from tools.unity_test_orchestrator.process_supervisor import (
            ProcessRecord)
        from tools.unity_test_orchestrator.models import (
            TerminationReason)
        self._env(FAKE_UNITY_MODE="crash")
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_TIMEOUT_CRASH)
        r = self._suite_result(self.out / "run")
        self.assertEqual(r["status"], "UNITY_CRASH")

    # ---- QA-3 NEW-1: manifested symlink verifies clean
    def test_verify_manifested_symlink_ok(self):
        d = self.out / "symev"
        d.mkdir()
        (d / "a.json").write_text("{}")
        os.symlink("a.json", d / "link")
        from tools.unity_test_orchestrator.evidence import write_manifest
        write_manifest(d)
        report = verify_evidence(d)
        self.assertTrue(report["ok"], report["problems"])

    # ---- QA-2 F-11: forbidden-token scan must not FP on namespaces
    def test_buildpipeline_namespace_filter_allowed(self):
        plan_path = self.out / "plan-ns.json"
        plan_path.write_text(json.dumps({
            "schemaVersion": 1, "project": "UnityProject",
            "unity": {"versionFromProject": True},
            "suites": [
                {"id": "s1", "platform": "EditMode",
                 "filter": "BuildPipelineTests.Foo", "graphics": False,
                 "timeoutSeconds": 30, "silenceTimeoutSeconds": 10,
                 "minimumTestCount": 1, "required": True,
                 "processIsolation": "suite"}]}))
        code = cli.main(["plan", "validate", "--plan", str(plan_path)])
        self.assertEqual(code, cli.EXIT_OK)
        # but a real flag-shaped token is still rejected
        plan_path.write_text(json.dumps({
            "schemaVersion": 1, "project": "UnityProject",
            "unity": {"versionFromProject": True},
            "suites": [
                {"id": "s1", "platform": "EditMode",
                 "filter": "A.B -buildTarget OSX", "graphics": False,
                 "timeoutSeconds": 30, "silenceTimeoutSeconds": 10,
                 "minimumTestCount": 1, "required": True,
                 "processIsolation": "suite"}]}))
        code = cli.main(["plan", "validate", "--plan", str(plan_path)])
        self.assertEqual(code, cli.EXIT_BAD_PLAN)

    # ---- QA-1 N1/D9-residual: UnityResolutionError must abort cleanly
    def test_prepare_unity_failure_aborts(self):
        self._env(FAKE_UNITY_MODE="pass")
        argv = ["run", "--repo", str(self.repo), "--plan", str(self.plan),
                "--candidate", "HEAD", "--output", str(self.out / "r2"),
                "--test-root", str(self.test_root),
                "--unity-binary", "/nonexistent/Unity"]
        code = cli.main(argv)
        self.assertEqual(code, cli.EXIT_INFRA)
        # no lock left, no worktree dirs left under test_root
        lock = FileLock.default_path(self.repo, "UnityProject")
        self.assertFalse(lock.exists())
        leftovers = [p for p in self.test_root.iterdir()
                     if p.is_dir()]
        self.assertEqual(leftovers, [])

    # ---- QA-3 NEW-4: cleanup must refuse a live run's state
    def test_cleanup_refuses_live_run_state(self):
        lock_path = FileLock.default_path(self.repo, "UnityProject")
        lock = FileLock(lock_path)
        lock.acquire("uto-20260101T000000Z-abcdef", self.repo,
                     "UnityProject")
        self.addCleanup(lambda: lock.release()
                        if lock.acquired else None)
        state = {"runId": "uto-20260101T000000Z-abcdef",
                 "testRoot": str(self.test_root),
                 "repo": str(self.repo.resolve()), "project": "UnityProject",
                 "outputDir": str(self.out),
                 "lockPath": str(lock_path),
                 "workspaces": {"candidate":
                                str(self.test_root /
                                    "uto-20260101T000000Z-abcdef"
                                    / "candidate")},
                 "suites": {}, "phase": "RUNNING_SUITE"}
        sp = self.out / "live-run-state.json"
        sp.write_text(json.dumps(state))
        code = cli.main(["cleanup", "--state", str(sp)])
        self.assertEqual(code, cli.EXIT_INFRA)
        self.assertTrue(lock_path.exists())

    # ---- QA-2 F-10: wallSeconds populated
    def test_wall_seconds_recorded(self):
        self._env(FAKE_UNITY_MODE="pass")
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_OK)
        r = self._suite_result(self.out / "run")
        self.assertGreaterEqual(r["wallSeconds"], 0.0)
        self.assertIsInstance(r["wallSeconds"], (int, float))

    # ---- QA-3 m8: summary.json hash mismatch coverage is in m13

    # ---- QA retest: resume --continue must refuse a LIVE run even with
    # no suite in RUNNING state (compile check, phase gaps)
    def test_resume_continue_refuses_live_run(self):
        self._env(FAKE_UNITY_MODE="pass")
        code = self._run("--no-compile-check", "--keep-workspaces")
        self.assertEqual(code, cli.EXIT_OK)
        state_p = self.out / "run" / "state.json"
        state = json.loads(state_p.read_text())
        # Simulate an in-flight run: phase COMPILING, no suite records,
        # and the run lock genuinely held by this process.
        lock_path = FileLock.default_path(self.repo, "UnityProject")
        lock = FileLock(lock_path)
        lock.acquire(state["runId"], self.repo, "UnityProject")
        self.addCleanup(lambda: lock.release()
                        if lock.acquired else None)
        state["phase"] = "COMPILING"
        state["suites"] = {}
        state_p.write_text(json.dumps(state))
        wt = pathlib.Path(state["workspaces"]["candidate"])
        self.assertTrue(wt.exists())
        code = cli.main(["resume", "--state", str(state_p),
                         "--continue", "--unity-binary", self.fake])
        self.assertEqual(code, cli.EXIT_INFRA)
        # the live run's worktree must NOT have been destroyed
        self.assertTrue(wt.exists())

    # ---- QA-3 D2: cleanup liveness gate cannot be waived by omitting
    # lockPath — the recomputed default lock is checked too
    def test_cleanup_live_lock_without_lockpath(self):
        lock_path = FileLock.default_path(self.repo, "UnityProject")
        lock = FileLock(lock_path)
        run_id = "uto-20260101T000000Z-abcdef"
        lock.acquire(run_id, self.repo, "UnityProject")
        self.addCleanup(lambda: lock.release()
                        if lock.acquired else None)
        state = {"runId": run_id, "testRoot": str(self.test_root),
                 "repo": str(self.repo.resolve()),
                 "project": "UnityProject",
                 "outputDir": str(self.out),
                 "workspaces": {}, "suites": {}, "phase": "RUNNING_SUITE"}
        sp = self.out / "live-state-nolockpath.json"
        sp.write_text(json.dumps(state))
        code = cli.main(["cleanup", "--state", str(sp)])
        self.assertEqual(code, cli.EXIT_INFRA)
        self.assertTrue(lock_path.exists())

    # ---- QA retest-3 F1/R3-1: the liveness gate must not key on the
    # forgeable `project` field — binding is by lock CONTENT, and every
    # *.lock in the repo's shared lock dir is examined.
    def test_cleanup_live_lock_forged_project(self):
        lock_path = FileLock.default_path(self.repo, "UnityProject")
        lock = FileLock(lock_path)
        run_id = "uto-20260101T000000Z-abcdef"
        lock.acquire(run_id, self.repo, "UnityProject")
        self.addCleanup(lambda: lock.release()
                        if lock.acquired else None)
        for tamper in ("omit", "bogus"):
            state = {"runId": run_id, "testRoot": str(self.test_root),
                     "repo": str(self.repo.resolve()),
                     "outputDir": str(self.out),
                     "workspaces": {}, "suites": {},
                     "phase": "RUNNING_SUITE"}
            if tamper == "bogus":
                state["project"] = "NotTheProject"  # wrong recompute key
            sp = self.out / f"live-state-{tamper}.json"
            sp.write_text(json.dumps(state))
            code = cli.main(["cleanup", "--state", str(sp)])
            self.assertEqual(code, cli.EXIT_INFRA,
                             f"gate waived by {tamper} project")
            self.assertTrue(lock_path.exists())

    # non-dict JSON body must refuse cleanly, not traceback
    def test_cleanup_non_dict_state_refused(self):
        sp = self.out / "array-state.json"
        sp.write_text("[1, 2, 3]")
        code = cli.main(["cleanup", "--state", str(sp)])
        self.assertEqual(code, cli.EXIT_INFRA)

    # QA-1 F5a: a forged state must not inject extra revision names —
    # revisions and workspaces must match exactly.
    def test_resume_continue_refuses_rogue_revision(self):
        self._env(FAKE_UNITY_MODE="pass")
        code = self._run("--no-compile-check", "--keep-workspaces")
        self.assertEqual(code, cli.EXIT_OK)
        state_p = self.out / "run" / "state.json"
        state = json.loads(state_p.read_text())
        sha = state["revisions"]["candidate"]["sha"]
        state["phase"] = "RUNNING_SUITE"
        state["suites"]["candidate-s1"] = {
            "status": "RUNNING", "pid": 2_000_000_039,
            "processStartPs": ""}
        state["revisions"]["rogue"] = {"sha": sha, "requested": "HEAD"}
        state_p.write_text(json.dumps(state))
        code = cli.main(["resume", "--state", str(state_p),
                         "--continue", "--unity-binary", self.fake])
        self.assertEqual(code, cli.EXIT_INFRA)

    # ---- QA-2 retest-4: cleanup receipts must land OUTSIDE the
    # manifest-sealed run dir — a cleanup that writes inside it would
    # deterministically break verify on a supported flow.
    def test_cleanup_keeps_sealed_evidence_verifiable(self):
        self._env(FAKE_UNITY_MODE="pass")
        code = self._run("--no-compile-check", "--keep-workspaces")
        self.assertEqual(code, cli.EXIT_OK)
        run_dir = self.out / "run"
        # dirty the surviving worktree so cleanup has real receipts to
        # archive — the exact case that used to write inside the seal
        wt = pathlib.Path(
            json.loads((run_dir / "state.json").read_text())
            ["workspaces"]["candidate"])
        (wt / "dirty-file.txt").write_text("operator change")
        state_p = run_dir / "state.json"
        code = cli.main(["cleanup", "--state", str(state_p)])
        self.assertEqual(code, cli.EXIT_OK)
        code = cli.main(["verify", "--evidence", str(run_dir)])
        self.assertEqual(code, cli.EXIT_OK,
                         "cleanup wrote inside the sealed run dir")
        self.assertFalse(any(p.is_dir() and p.name.endswith("-cleanup")
                             for p in run_dir.iterdir()))

    # ---- QA-1 N1 / QA-3 R4-3: an unenumerable lock dir is not proof of
    # a dead run — refuse while workspaces are at stake
    def test_cleanup_refuses_when_lock_dir_unreadable(self):
        lock_dir = FileLock.lock_dir(self.repo)
        lock_dir.mkdir(parents=True, exist_ok=True)
        lock = FileLock(lock_dir / "held.lock")
        lock.acquire("uto-20260101T000000Z-abcdef", self.repo,
                     "UnityProject")
        self.addCleanup(lambda: lock.release()
                        if lock.acquired else None)
        state = {"runId": "uto-20260101T000000Z-abcdef",
                 "testRoot": str(self.test_root),
                 "repo": str(self.repo.resolve()),
                 "outputDir": str(self.out),
                 "workspaces": {"candidate": str(
                     self.test_root / "uto-20260101T000000Z-abcdef"
                     / "candidate")},
                 "suites": {}, "phase": "RUNNING_SUITE"}
        sp = self.out / "unreadable-lockdir.json"
        sp.write_text(json.dumps(state))
        os.chmod(lock_dir, 0)  # glob now fails outright
        self.addCleanup(lambda: os.chmod(lock_dir, 0o755))
        try:
            code = cli.main(["cleanup", "--state", str(sp)])
        finally:
            os.chmod(lock_dir, 0o755)
        self.assertEqual(code, cli.EXIT_INFRA)
        self.assertTrue(lock.path.exists())

    # ---- QA-3 D7 / QA-1 F4: a FIFO at the lock path must not hang
    def test_fifo_lock_path_never_hangs(self):
        lock_path = FileLock.default_path(self.repo, "UnityProject")
        lock_path.parent.mkdir(parents=True, exist_ok=True)
        os.mkfifo(lock_path)
        lock = FileLock(lock_path)
        with self.assertRaises(LockConflict):
            lock.read()
        self.assertFalse(lock.is_stale())  # foreign object ≠ stale lock
        state = {"runId": "uto-20260101T000000Z-abcdef",
                 "testRoot": str(self.test_root),
                 "repo": str(self.repo.resolve()),
                 "project": "UnityProject",
                 "outputDir": str(self.out),
                 "lockPath": str(lock_path),
                 "workspaces": {}, "suites": {}, "phase": "FAILED"}
        sp = self.out / "fifo-state.json"
        sp.write_text(json.dumps(state))
        code = cli.main(["cleanup", "--state", str(sp)])
        self.assertEqual(code, cli.EXIT_OK)
        self.assertTrue(lock_path.exists())  # FIFO never unlinked

    # ---- QA-2 D1 / QA-3 D4: compile-failure results are hash-pinned
    def test_compile_failure_result_pinned(self):
        self._env(FAKE_UNITY_MODE="compile-error")
        code = self._run()  # compile check on → all suites COMPILE_FAILURE
        self.assertEqual(code, cli.EXIT_INFRA)
        state_p = self.out / "run" / "state.json"
        state = json.loads(state_p.read_text())
        rec = state["suites"]["candidate-s1"]
        self.assertEqual(rec["status"], "COMPILE_FAILURE")
        self.assertTrue(rec.get("resultSha256"))
        # tamper the recorded verdict → resume must catch it
        res_p = (self.out / "run" / "suites" / "candidate-s1"
                 / "result.json")
        res = json.loads(res_p.read_text())
        res["status"] = "PASS"
        res_p.write_text(json.dumps(res))
        state["phase"] = "RUNNING_SUITE"
        state_p.write_text(json.dumps(state))
        code = cli.main(["resume", "--state", str(state_p),
                         "--continue", "--unity-binary", self.fake])
        self.assertEqual(code, cli.EXIT_INFRA)

    # ---- QA-2 D1: a result.json with no recorded pin is re-executed,
    # never trusted
    def test_unpinned_result_is_reexecuted(self):
        self._env(FAKE_UNITY_MODE="fail")
        code = self._run("--no-compile-check", "--keep-workspaces")
        self.assertEqual(code, cli.EXIT_TEST_FAILURE)
        state_p = self.out / "run" / "state.json"
        state = json.loads(state_p.read_text())
        res_p = (self.out / "run" / "suites" / "candidate-s1"
                 / "result.json")
        res = json.loads(res_p.read_text())
        res["status"] = "PASS"          # forge a pass
        res_p.write_text(json.dumps(res))
        # strip the pin so _hash_check has nothing to compare
        rec = state["suites"]["candidate-s1"]
        rec.pop("resultSha256", None)
        rec.pop("resultPath", None)
        state["phase"] = "RUNNING_SUITE"
        state_p.write_text(json.dumps(state))
        code = cli.main(["resume", "--state", str(state_p),
                         "--continue", "--unity-binary", self.fake])
        self.assertEqual(code, cli.EXIT_TEST_FAILURE)
        res = json.loads(res_p.read_text())
        self.assertEqual(res["status"], "TEST_FAILURE")  # re-run, real

    # ---- QA-1 F5 / QA-3 D3: a Hub-shaped path outside the Hub is not
    # implicitly trusted on resume
    def test_resume_refuses_shaped_hub_path(self):
        self._env(FAKE_UNITY_MODE="pass")
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_OK)
        state_p = self.out / "run" / "state.json"
        state = json.loads(state_p.read_text())
        evil = (self.out / "planted" / "Editor" / "6000.3.22f1"
                / "Unity.app" / "Contents" / "MacOS" / "Unity")
        evil.parent.mkdir(parents=True)
        evil.write_text("#!/bin/sh\necho pwned\n")
        evil.chmod(0o755)
        state["phase"] = "RUNNING_SUITE"
        state["unity"]["path"] = str(evil)
        state["suites"]["candidate-s1"] = {
            "status": "RUNNING", "pid": 2_000_000_036,
            "processStartPs": ""}
        state_p.write_text(json.dumps(state))
        code = cli.main(["resume", "--state", str(state_p),
                         "--continue"])
        self.assertEqual(code, cli.EXIT_INFRA)

    # ---- QA-1 F6 / QA-3 D9: outputDir must be the state file's own dir
    def test_resume_continue_refuses_foreign_outputdir(self):
        self._env(FAKE_UNITY_MODE="pass")
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_OK)
        state_p = self.out / "run" / "state.json"
        state = json.loads(state_p.read_text())
        state["phase"] = "RUNNING_SUITE"
        state["outputDir"] = str(self.out / "elsewhere")
        state["suites"]["candidate-s1"] = {
            "status": "RUNNING", "pid": 2_000_000_037,
            "processStartPs": ""}
        state_p.write_text(json.dumps(state))
        code = cli.main(["resume", "--state", str(state_p),
                         "--continue", "--unity-binary", self.fake])
        self.assertEqual(code, cli.EXIT_INFRA)

    # ---- QA-1 F7: missing testRoot refuses instead of silently
    # skipping leftover handling
    def test_resume_continue_refuses_missing_testroot(self):
        self._env(FAKE_UNITY_MODE="pass")
        code = self._run("--no-compile-check")
        self.assertEqual(code, cli.EXIT_OK)
        state_p = self.out / "run" / "state.json"
        state = json.loads(state_p.read_text())
        state["phase"] = "RUNNING_SUITE"
        state.pop("testRoot", None)
        state["suites"]["candidate-s1"] = {
            "status": "RUNNING", "pid": 2_000_000_038,
            "processStartPs": ""}
        state_p.write_text(json.dumps(state))
        code = cli.main(["resume", "--state", str(state_p),
                         "--continue", "--unity-binary", self.fake])
        self.assertEqual(code, cli.EXIT_INFRA)

    # ---- QA-3 D6: a prunable worktree registration must not block
    # --continue
    def test_resume_continue_after_worktree_dir_deleted(self):
        self._env(FAKE_UNITY_MODE="pass")
        code = self._run("--no-compile-check", "--keep-workspaces")
        self.assertEqual(code, cli.EXIT_OK)
        state_p = self.out / "run" / "state.json"
        state = json.loads(state_p.read_text())
        wt = pathlib.Path(state["workspaces"]["candidate"])
        # operator deletes the dir but the git registration lingers
        shutil.rmtree(wt)
        state["phase"] = "RUNNING_SUITE"
        state["suites"]["candidate-s1"] = {
            "status": "RUNNING", "pid": 2_000_000_039,
            "processStartPs": ""}
        state_p.write_text(json.dumps(state))
        code = cli.main(["resume", "--state", str(state_p),
                         "--continue", "--unity-binary", self.fake])
        self.assertEqual(code, cli.EXIT_OK)
        self.assertTrue(wt.exists())
        self.assertEqual(helpers.git(wt, "rev-parse", "HEAD"),
                         state["revisions"]["candidate"]["sha"])

    # ---- QA-2 m8: merged differential preserved in summary
    def test_summary_carries_merged_differential(self):
        self._env(FAKE_UNITY_MODE_BASE="pass",
                  FAKE_UNITY_MODE_CANDIDATE="fail")
        code = self._run("--no-compile-check", differential=True)
        self.assertEqual(code, cli.EXIT_REGRESSION)
        summary = self._summary(self.out / "run")
        diff = summary["differential"]
        self.assertIsInstance(diff, dict)
        self.assertTrue(diff["regressionDetected"])
        self.assertTrue(diff["entries"])
        self.assertEqual(summary["verdict"], "REGRESSION")


if __name__ == "__main__":
    unittest.main()
