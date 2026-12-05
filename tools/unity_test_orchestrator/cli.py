"""CLI for the Unity test orchestrator.

Subcommands: ``plan validate``, ``run``, ``differential``, ``resume``,
``verify``, ``cleanup``, ``dry-run``. Exit codes:

    0 all required suites passed
    2 test failures
    3 infrastructure failure
    4 timeout/crash
    5 invalid plan
    6 evidence verification failure
    7 candidate regression
    8 lock conflict
"""
from __future__ import annotations

import argparse
import datetime
import json
import os
import pathlib
import platform
import re
import signal
import subprocess
import sys
import time

from . import evidence, locking, log_parser, nunit_parser, plan_loader
from . import resume as resume_mod
from . import unity_command, workspace as ws_mod
from .differential import DifferentialEngine
from .locking import FileLock, LockConflict
from .models import (DiffClass, RunPhase, RunStatus, SuiteResult,
                     TerminationReason)
from .verify import verify_evidence
from .process_supervisor import SubprocessSupervisor
from .state import JsonStateStore
from .unity_command import (UnityBinaryResolver, UnityResolutionError,
                            build_compile_command, build_test_command)

EXIT_OK = 0
EXIT_TEST_FAILURE = 2
EXIT_INFRA = 3
EXIT_TIMEOUT_CRASH = 4
EXIT_BAD_PLAN = 5
EXIT_VERIFY_FAIL = 6
EXIT_REGRESSION = 7
EXIT_LOCK = 8

_CANCELLED = {"flag": False}


def _utcnow() -> str:
    return datetime.datetime.now(datetime.timezone.utc).strftime(
        "%Y-%m-%dT%H:%M:%S.%f")[:-3] + "Z"


def _utc_compact() -> str:
    return datetime.datetime.now(datetime.timezone.utc).strftime(
        "%Y%m%dT%H%M%SZ")


def _install_signal_handlers() -> None:
    def _handler(signum, frame):  # noqa: ARG001
        _CANCELLED["flag"] = True
    for sig in (signal.SIGINT, signal.SIGTERM):
        try:
            signal.signal(sig, _handler)
        except (OSError, ValueError):
            pass


def _cancelled() -> bool:
    return _CANCELLED["flag"]


def _status_exit(status: RunStatus) -> int:
    if status == RunStatus.PASS:
        return 0
    if status in (RunStatus.TIMEOUT, RunStatus.SILENCE_TIMEOUT,
                  RunStatus.UNITY_CRASH, RunStatus.PROCESS_LOST,
                  RunStatus.CANCELLED):
        return EXIT_TIMEOUT_CRASH
    if status in (RunStatus.TEST_FAILURE, RunStatus.ZERO_TESTS):
        return EXIT_TEST_FAILURE
    if status == RunStatus.LOCK_CONFLICT:
        return EXIT_LOCK
    return EXIT_INFRA


def _worst_exit(codes) -> int:
    """Precedence: infra > verify > plan > lock > regression > timeout >
    test failure > pass. A regression is never masked by a crash code."""
    order = {0: 0, 2: 1, 4: 2, 7: 3, 8: 4, 5: 5, 6: 6, 3: 7}
    return max(codes, key=lambda c: order.get(c, 8), default=0)


def _suite_dir_name(rev_name: str, suite_id: str) -> str:
    return f"{rev_name}-{suite_id}" if rev_name else suite_id


class Runner:
    """Application services: PrepareRun/ExecuteSuite/ExecuteMatrix/
    ExecuteDifferential/ResumeRun/CleanupOwnedWorkspace."""

    def __init__(self, repo, plan_path, output, test_root=None,
                 unity_binary="", compile_check=True, keep_workspaces=False,
                 cancel_checker=None, run_id="", resume_state=False):
        self.repo = pathlib.Path(repo).resolve()
        self.plan_path = pathlib.Path(plan_path)
        self.output = pathlib.Path(output).resolve()
        if self.repo in self.output.parents or self.output == self.repo:
            raise ws_mod.WorkspaceError(
                f"--output {self.output} must not be inside the "
                f"repository under test ({self.repo})")
        self.test_root = (pathlib.Path(test_root).resolve() if test_root
                          else self.repo.parent / ".testcopies")
        if (self.test_root in self.output.parents
                or self.test_root == self.output
                or self.output in self.test_root.parents):
            raise ws_mod.WorkspaceError(
                f"--output {self.output} and --test-root "
                f"{self.test_root} must not overlap — disposable "
                f"worktrees are not evidence")
        self.unity_binary_arg = unity_binary
        self.compile_check = compile_check
        self.keep_workspaces = keep_workspaces
        self.cancel_checker = cancel_checker or _cancelled
        self.run_id = run_id or f"uto-{_utc_compact()}-{os.urandom(3).hex()}"
        self.resume_state = resume_state
        self.supervisor = SubprocessSupervisor()
        self.lock: FileLock | None = None
        self.state: JsonStateStore | None = None
        self.manager: ws_mod.GitWorkspaceManager | None = None
        self.plan = None
        self.binary = None

    # ------------------------------------------------------------------
    def prepare(self, revisions: dict) -> dict:
        """Validate plan, acquire lock, create workspaces, resolve Unity."""
        plan = plan_loader.load_plan(self.plan_path)
        self.plan = plan
        self.output.mkdir(parents=True, exist_ok=True)
        self.state = JsonStateStore(self.output / "state.json")
        st = self.state
        if st.path.is_file() and not self.resume_state:
            # An output dir that already holds a run state belongs to
            # that run — mixing evidence would corrupt both manifests.
            raise ws_mod.WorkspaceError(
                f"output dir {self.output} already contains a state.json "
                f"— refusing to mix evidence with a previous run")
        if self.resume_state and st.path.is_file():
            st.load()  # keep the interrupted run's suite records
            # Foreign/legacy state files may lack keys this schema writes —
            # merge defaults so later indexing can never KeyError.
            for k, v in JsonStateStore(st.path).data.items():
                st.data.setdefault(k, v)
        st.data["runId"] = self.run_id
        st.data["repo"] = str(self.repo)
        st.data["planPath"] = str(self.plan_path)
        st.data["planSha256"] = plan.plan_sha256
        st.data["project"] = plan.project
        st.data["outputDir"] = str(self.output)
        st.data["testRoot"] = str(self.test_root)
        st.data["compileCheck"] = self.compile_check
        st.data["keepWorkspaces"] = self.keep_workspaces
        st.data["createdUtc"] = _utcnow()
        st.save()
        evidence.write_json(self.output / "plan.json", plan.to_dict())
        (self.output / "plan.sha256").write_text(plan.plan_sha256 + "\n",
                                                 encoding="utf-8")
        st.transition(RunPhase.VALIDATED, _utcnow())

        project_rel = plan.project
        lock_path = FileLock.default_path(self.repo, project_rel)
        self.lock = FileLock(lock_path)
        try:
            receipt = self.lock.acquire(self.run_id, self.repo, project_rel)
        except LockConflict:
            foreign = FileLock(lock_path)
            try:
                stale = foreign.is_stale()
            except LockConflict:
                stale = False
            if not stale:
                evidence.write_json(self.output / "lock-receipt.json", {
                    "acquired": False,
                    "holder": foreign.describe_holder()})
                raise
            recovered = foreign.recover_stale(self.output)
            receipt = self.lock.acquire(self.run_id, self.repo, project_rel)
            receipt["recoveredStaleLock"] = str(recovered)
        st.data["lockPath"] = str(lock_path)
        st.transition(RunPhase.LOCKED, _utcnow())
        evidence.write_json(self.output / "lock-receipt.json",
                            {"acquired": True, "lock": str(lock_path),
                             "content": {k: v for k, v in receipt.items()
                                         if k != "ownerToken"}})

        self.manager = ws_mod.GitWorkspaceManager(self.repo, self.test_root)
        resolved = {}
        for name, ref in revisions.items():
            sha = ws_mod.resolve_revision(self.repo, ref)
            wt = self.manager.create_worktree(sha, self.run_id, name)
            resolved[name] = {"requested": ref, "sha": sha,
                              "worktree": str(wt),
                              "statusBefore": self.manager.status_porcelain(wt)}
            st.data["workspaces"][name] = str(wt)
        st.data["revisions"] = {
            n: {"sha": r["sha"], "requested": r["requested"]}
            for n, r in resolved.items()}
        st.transition(RunPhase.WORKSPACE_READY, _utcnow())
        evidence.write_json(self.output / "revisions.json",
                            {n: r["sha"] for n, r in resolved.items()})
        evidence.write_json(self.output / "workspaces.json", {
            n: {"worktree": r["worktree"], "sha": r["sha"],
                "statusBefore": r["statusBefore"]}
            for n, r in resolved.items()})

        resolver = UnityBinaryResolver()
        first_project = next(iter(resolved.values()))["worktree"]
        project_path = pathlib.Path(first_project) / project_rel
        if self.unity_binary_arg:
            if not pathlib.Path(self.unity_binary_arg).is_file():
                raise UnityResolutionError(
                    f"Unity binary not found: {self.unity_binary_arg}")
            version = unity_command.read_project_version(project_path)
            self.binary = unity_command.UnityBinary(
                path=self.unity_binary_arg, version=version,
                project_version_sha256=unity_command.sha256_file(
                    project_path / "ProjectSettings" / "ProjectVersion.txt"),
                packages_lock_sha256="")
        else:
            self.binary = resolver.resolve(
                project_path,
                pinned_version=plan.unity_version)
        st.data["unity"] = self.binary.to_dict()
        evidence.write_json(self.output / "environment.json", {
            "runId": self.run_id,
            "utc": _utcnow(),
            "python": sys.version,
            "platform": platform.platform(),
            "repo": str(self.repo),
            "unity": self.binary.to_dict(),
            "planSha256": plan.plan_sha256,
            "playerBuild": False,
        })
        return resolved

    # ------------------------------------------------------------------
    @staticmethod
    def _package_hashes(project_path) -> dict:
        """SHA-256 of manifest/lock — the deterministic package-mutation
        detector (log lines are too noisy: cold imports legitimately
        resolve packages)."""
        hashes = {}
        for rel in ("Packages/manifest.json", "Packages/packages-lock.json"):
            p = pathlib.Path(project_path) / rel
            hashes[rel] = (unity_command.sha256_file(p)
                           if p.is_file() else "")
        return hashes

    def execute_suite(self, revision_name: str, worktree, sha: str,
                      suite) -> SuiteResult:
        """Run one suite in one isolated worktree with full evidence."""
        out_dir = self.output / "suites" / _suite_dir_name(
            revision_name, suite.suite_id)
        out_dir.mkdir(parents=True, exist_ok=True)
        project_path = pathlib.Path(worktree) / self.plan.project
        xml_path = out_dir / "results.xml"
        log_path = out_dir / "unity.log"
        stdout_path = out_dir / "stdout.log"
        attempts = []
        result = None
        t0_wall = time.monotonic()
        for attempt in range(1 + suite.max_retries):
            if attempt > 0:
                # Preserve the previous attempt's raw evidence instead of
                # overwriting it — the first failure must survive retries.
                for f, tag in ((xml_path, "results"),
                               (log_path, "unity"),
                               (out_dir / "process.json", "process"),
                               (out_dir / "command.json", "command"),
                               (stdout_path, "stdout")):
                    if f.is_file():
                        f.rename(f.with_name(
                            f"{tag}-a{attempt - 1}{f.suffix}"))
            xml_path.unlink(missing_ok=True)
            log_path.unlink(missing_ok=True)
            launched_epoch = time.time()
            pkg_before = self._package_hashes(project_path)
            argv = build_test_command(
                self.binary.path, project_path, suite.platform.value,
                suite.test_filter, xml_path, log_path, suite.graphics)
            evidence.write_json(out_dir / "command.json", {
                "argv": argv, "attempt": attempt,
                "utc": _utcnow(), "cwd": str(worktree)})
            self.state.transition(RunPhase.RUNNING_SUITE, _utcnow())
            srec = self.state.suite(_suite_dir_name(revision_name,
                                                    suite.suite_id))
            proc, record = self.supervisor.launch(
                argv, cwd=worktree, stdout_path=stdout_path)
            record._stdout_path = str(stdout_path)
            srec.update({"status": "RUNNING", "pid": record.pid,
                         "processStart": record.start_utc,
                         "processStartPs": locking.pid_start_time(
                             record.pid) or "",
                         "pgid": record.pgid})
            self.state.save()
            record = self.supervisor.monitor(
                proc, record, log_path,
                wall_timeout=suite.timeout_seconds,
                silence_timeout=suite.silence_timeout_seconds,
                cancel_checker=self.cancel_checker)
            evidence.write_json(out_dir / "process.json", record.to_dict())
            result = self.classify(record, xml_path, log_path, suite,
                                   sha, worktree, launched_epoch,
                                   pkg_before=pkg_before,
                                   project_path=project_path)
            attempts.append({"attempt": attempt,
                             "status": result.status.value,
                             "exitCode": record.exit_code,
                             "terminationReason": record.termination_reason})
            # Retries exist for flaky test/diagnostic outcomes. A
            # supervisor-driven terminal status — above all CANCELLED —
            # must never spawn a fresh Unity process group.
            if (result.status in (RunStatus.PASS, RunStatus.CANCELLED,
                                  RunStatus.TIMEOUT,
                                  RunStatus.SILENCE_TIMEOUT,
                                  RunStatus.UNITY_CRASH,
                                  RunStatus.COMPILE_FAILURE,
                                  RunStatus.INFRA_ERROR)
                    or attempt >= suite.max_retries):
                break
        result.attempts = attempts
        result.retried = len(attempts) > 1
        result.wall_seconds = round(time.monotonic() - t0_wall, 3)
        if result.retried and result.status == RunStatus.PASS:
            result.detail = ("RETRY_PASSED — first attempt: "
                             + attempts[0]["status"])
        self._write_suite_evidence(out_dir, result)
        result_json = out_dir / "result.json"
        srec.update({"status": result.status.value,
                     "xmlPath": str(xml_path),
                     "logPath": str(log_path),
                     "resultPath": str(result_json),
                     "resultSha256": evidence.sha256_file(result_json)
                     if result_json.is_file() else "",
                     "xmlSha256": evidence.sha256_file(xml_path)
                     if xml_path.is_file() else "",
                     "logSha256": evidence.sha256_file(log_path)
                     if log_path.is_file() else "",
                     "attempts": attempts})
        self.state.save()
        self.state.transition(RunPhase.SUITE_FINISHED, _utcnow())
        return result

    # ------------------------------------------------------------------
    def classify(self, record, xml_path, log_path, suite, sha, worktree,
                 launched_epoch, pkg_before=None, project_path=None) -> SuiteResult:
        """Canonical status classification — never trust the exit code."""
        st = SuiteResult(suite_id=suite.suite_id, revision=sha,
                         status=RunStatus.INFRA_ERROR,
                         exit_code=record.exit_code,
                         xml_path=str(xml_path), log_path=str(log_path),
                         graphics=suite.graphics,
                         platform=suite.platform.value)
        tr = TerminationReason(record.termination_reason)
        if tr == TerminationReason.WALL_TIMEOUT:
            st.status, st.detail = RunStatus.TIMEOUT, "wall timeout"
            return st
        if tr == TerminationReason.SILENCE_TIMEOUT:
            st.status, st.detail = RunStatus.SILENCE_TIMEOUT, "silence timeout"
            return st
        if tr == TerminationReason.PROCESS_LOST:
            st.status, st.detail = RunStatus.PROCESS_LOST, "pid lost"
            return st
        if tr == TerminationReason.CANCELLED:
            st.status, st.detail = RunStatus.CANCELLED, "cancelled"
            return st

        report = log_parser.UnityLogParser().parse(log_path)
        st.warnings = report.warning_fingerprints()
        if not log_path.is_file():
            st.status = RunStatus.INFRA_ERROR
            st.detail = ("mandated -logFile was never produced — "
                         "nothing about this run can be trusted")
            return st
        if report.has_build_marker:
            st.status = RunStatus.INFRA_ERROR
            st.detail = "unexpected player build markers in log"
            return st
        if report.has_crash or (isinstance(record.exit_code, int)
                                and record.exit_code < 0):
            # A crash outranks abort/prep-failure signatures — crash dumps
            # are routinely followed by 'Aborting batchmode' lines.
            st.status = RunStatus.UNITY_CRASH
            st.detail = f"crash signature (exit {record.exit_code})"
            return st
        if report.has_compile_error:
            st.status = RunStatus.COMPILE_FAILURE
            st.detail = "compiler errors in Unity log"
            return st
        if report.has_abort:
            st.status = RunStatus.INFRA_ERROR
            st.detail = "Unity aborted batchmode mid-run"
            return st
        if report.has_playmode_prep_failure:
            st.status = RunStatus.INFRA_ERROR
            st.detail = "PlayMode preparation failure signature in log"
            return st
        # MM-06: the binary that ran must be the binary the log reports.
        try:
            with open(log_path, "r", encoding="utf-8",
                      errors="replace") as fh:
                log_head = fh.read(1 << 16)
        except OSError:
            log_head = ""
        logged_version = UnityBinaryResolver.version_in_log(log_head)
        if not logged_version:
            st.status = RunStatus.INFRA_ERROR
            st.detail = "no Unity version line in log — binary unverifiable"
            return st
        if self.binary is not None and \
                logged_version != self.binary.version:
            st.status = RunStatus.INFRA_ERROR
            st.detail = (f"Unity version mismatch: log reports "
                         f"{logged_version}, resolved "
                         f"{self.binary.version}")
            return st
        mutated = report.has_package_mutation
        if not mutated and pkg_before is not None and project_path is not None:
            mutated = (self._package_hashes(project_path) != pkg_before)
        if mutated:
            st.status = RunStatus.INFRA_ERROR
            st.detail = "package manager mutation during test run"
            return st
        if not xml_path.is_file():
            st.status = RunStatus.NO_XML
            st.detail = f"exit {record.exit_code} but no XML produced"
            return st
        if nunit_parser.is_stale(xml_path, launched_epoch):
            st.status = RunStatus.STALE_XML
            st.detail = "XML mtime predates this run"
            return st
        try:
            parsed = nunit_parser.NUnitXmlParser().parse(xml_path)
        except (nunit_parser.MalformedXml,
                nunit_parser.InconsistentTotals) as exc:
            st.status = RunStatus.MALFORMED_XML
            st.detail = str(exc)[:300]
            return st
        st.total = parsed.total
        st.passed = parsed.passed
        st.failed = parsed.failed
        st.skipped = parsed.skipped
        st.inconclusive = parsed.inconclusive
        st.test_cases = parsed.cases
        st.duplicate_names = parsed.duplicates
        if parsed.duplicates:
            st.status = RunStatus.MALFORMED_XML
            st.detail = f"duplicate test names: {parsed.duplicates[:5]}"
            return st
        if parsed.total == 0:
            st.status = RunStatus.ZERO_TESTS
            st.detail = "filter executed zero tests"
            return st
        if parsed.total < suite.minimum_test_count:
            st.status = RunStatus.INFRA_ERROR
            st.detail = (f"total {parsed.total} < minimumTestCount "
                         f"{suite.minimum_test_count}")
            return st
        if parsed.failed > 0:
            st.status = RunStatus.TEST_FAILURE
            st.detail = f"{parsed.failed} failed of {parsed.total}"
            return st
        if parsed.skipped > 0 or parsed.inconclusive > 0:
            st.status = RunStatus.TEST_FAILURE
            st.detail = (f"prohibited non-terminal results: "
                         f"{parsed.skipped} skipped, "
                         f"{parsed.inconclusive} inconclusive")
            return st
        if isinstance(record.exit_code, int) and record.exit_code != 0:
            st.status = RunStatus.INFRA_ERROR
            st.detail = (f"Unity exit {record.exit_code} with passing XML — "
                         f"result not trustworthy")
            return st
        head = ws_mod.git_stdout(pathlib.Path(worktree), "rev-parse", "HEAD")
        if head.lower() != sha.lower():
            st.status = RunStatus.INFRA_ERROR
            st.detail = f"revision drifted: {head} != {sha}"
            return st
        unexpected = report.unexpected(suite.allowed_warnings)
        if unexpected:
            st.status = RunStatus.TEST_FAILURE
            st.detail = ("unexpected warning fingerprints: "
                         + "; ".join(f.fingerprint[:120]
                                    for f in unexpected[:5]))
            return st
        st.status = RunStatus.PASS
        return st

    # ------------------------------------------------------------------
    def _write_suite_evidence(self, out_dir, result: SuiteResult) -> None:
        evidence.write_json(out_dir / "result.json", result.to_dict())
        evidence.write_json(out_dir / "normalized-tests.json", {
            "suiteId": result.suite_id,
            "totals": result.to_dict()["totals"],
            "duplicates": result.duplicate_names,
            "cases": [c.to_dict() for c in result.test_cases],
        })
        evidence.write_json(out_dir / "warnings.json",
                            [w.to_dict() for w in result.warnings])

    # ------------------------------------------------------------------
    def env_for(self, revision: str, suite) -> dict:
        """Per-revision environment: a candidate that bumps
        ProjectVersion.txt must surface as INFRA_MISMATCH, not silently
        run under the base revision's Unity."""
        wt = (self.state.data.get("workspaces", {}) or {}).get(revision)
        pver_sha = ""
        if wt:
            pv = pathlib.Path(wt) / self.plan.project / \
                "ProjectSettings" / "ProjectVersion.txt"
            pver_sha = (unity_command.sha256_file(pv)
                        if pv.is_file() else "")
        return {
            "unityVersion": self.binary.version if self.binary else "",
            "unityPath": self.binary.path if self.binary else "",
            "projectVersionSha256": pver_sha,
            "planSha256": self.plan.plan_sha256 if self.plan else "",
            "graphics": suite.graphics,
            "platform": suite.platform.value,
            "testFilter": suite.test_filter,
            "timeoutSeconds": suite.timeout_seconds,
            "silenceTimeoutSeconds": suite.silence_timeout_seconds,
        }

    # ------------------------------------------------------------------
    def finalize(self, results: dict, diff=None, verdict="",
                 terminal: RunPhase = RunPhase.COMPLETED) -> dict:
        """summary → inventory archive → EVIDENCE_FINALIZED → owned cleanup →
        terminal phase → manifest (manifest therefore covers the final state)."""
        inventories = {}
        if self.manager is not None:
            inv_dir = self.output / "workspaces-inventory"
            for name, wt in list(self.state.data["workspaces"].items()):
                p = pathlib.Path(wt)
                if not p.exists():
                    continue
                try:
                    inventories[name] = (
                        self.manager.archive_dirty_inventory(p, inv_dir))
                except Exception as exc:
                    # A corrupt worktree must not abort finalization — the
                    # failure is evidence too.
                    inventories[name] = {"worktree": str(p),
                                         "error": str(exc)}
        summary = {
            "runId": self.run_id,
            "utc": _utcnow(),
            "revisions": self.state.data["revisions"],
            "playerBuild": False,
            "suites": {k: r.to_dict() for k, r in results.items()},
            "differential": (diff.to_dict()
                             if hasattr(diff, "to_dict") else diff),
            "verdict": verdict,
            "workspaceInventories": inventories,
        }
        evidence.write_json(self.output / "summary.json", summary)
        self._write_summary_md(results, diff, verdict)
        self.state.transition(RunPhase.EVIDENCE_FINALIZED, _utcnow())
        if not self.keep_workspaces and self.manager is not None:
            self.state.transition(RunPhase.CLEANUP_READY, _utcnow())
            run_dirs = set()
            cleanup_failures = []
            for name in list(self.state.data["workspaces"]):
                run_dirs.add(
                    pathlib.Path(self.state.data["workspaces"][name]).parent)
                try:
                    self.manager.remove_worktree(
                        self.state.data["workspaces"][name],
                        archive_dir=self.output / "workspaces-inventory")
                except (ws_mod.WorkspaceError, OSError) as exc:
                    cleanup_failures.append(
                        f"{name}: {exc}")  # never invisible in the summary
            for d in run_dirs:
                try:
                    d.rmdir()  # only succeeds when the run dir is empty
                except OSError:
                    pass
            if cleanup_failures:
                self.state.data["cleanupFailures"] = cleanup_failures
                summary["cleanupFailures"] = cleanup_failures
                evidence.write_json(self.output / "summary.json", summary)
        self.state.data["completedUtc"] = _utcnow()
        self.state.transition(terminal, _utcnow())
        manifest = evidence.write_manifest(self.output)
        return manifest

    def _write_summary_md(self, results, diff, verdict) -> None:
        lines = ["# Run summary", "",
                 f"runId: `{self.run_id}`", f"verdict: **{verdict}**", ""]
        lines.append("| suite | status | total | failed | detail |")
        lines.append("|---|---|---|---|---|")
        for key, r in results.items():
            lines.append(f"| {key} | {r.status.value} | {r.total} | "
                         f"{r.failed} | {r.detail} |")
        if diff is not None:
            d = diff.to_dict() if hasattr(diff, "to_dict") else diff
            lines += ["", "## Differential", ""]
            lines.append(f"regressionDetected: {d['regressionDetected']}")
            lines.append(
                f"zeroNewFailureDelta: {d['zeroNewFailureDelta']}")
            if d.get("unresolvedFailures"):
                lines.append("")
                lines.append("Unresolved failures:")
                for f in d["unresolvedFailures"]:
                    lines.append(f"- `{f}`")
            for e in d.get("entries", []):
                cls = e["classification"] if isinstance(e, dict) \
                    else e.classification.value
                sid = e["suiteId"] if isinstance(e, dict) else e.suite_id
                sub = e["subject"] if isinstance(e, dict) else e.subject
                det = e["detail"] if isinstance(e, dict) else e.detail
                lines.append(f"- {cls} `{sid}` `{sub}` {det}")
        lines.append("")
        (self.output / "summary.md").write_text("\n".join(lines),
                                               encoding="utf-8")

    # ------------------------------------------------------------------
    def release_lock(self) -> None:
        if self.lock is not None and self.lock.acquired:
            try:
                self.lock.release()
            except LockConflict:
                pass

    def abort(self) -> None:
        """Best-effort release of everything a failed ``prepare`` may be
        holding: owned worktrees (tracked in-memory, so even a partially
        created set is covered) and the run lock."""
        try:
            if self.manager is not None:
                run_dirs = set()
                for p in list(self.manager._owned):
                    run_dirs.add(pathlib.Path(p).parent)
                    try:
                        self.manager.remove_worktree(
                            p, archive_dir=self.output
                            / "workspaces-inventory")
                    except Exception:
                        pass
                for d in run_dirs:
                    try:
                        d.rmdir()  # only when the run dir is empty
                    except OSError:
                        pass
        finally:
            self.release_lock()


def _parse_args(argv):
    p = argparse.ArgumentParser(
        prog="unity_test_orchestrator",
        description="Deterministic isolated Unity test orchestrator")
    sub = p.add_subparsers(dest="cmd", required=True)

    pv = sub.add_parser("plan")
    pv.add_argument("action", choices=["validate"])
    pv.add_argument("--plan", required=True)

    dr = sub.add_parser("dry-run")
    dr.add_argument("--repo", required=True)
    dr.add_argument("--plan", required=True)
    dr.add_argument("--project", default=None)

    rn = sub.add_parser("run")
    rn.add_argument("--repo", required=True)
    rn.add_argument("--plan", required=True)
    rn.add_argument("--candidate", required=True)
    rn.add_argument("--output", required=True)
    rn.add_argument("--test-root", default=None)
    rn.add_argument("--unity-binary", default="")
    rn.add_argument("--no-compile-check", action="store_true")
    rn.add_argument("--keep-workspaces", action="store_true")

    df = sub.add_parser("differential")
    df.add_argument("--repo", required=True)
    df.add_argument("--plan", required=True)
    df.add_argument("--base", required=True)
    df.add_argument("--candidate", required=True)
    df.add_argument("--output", required=True)
    df.add_argument("--test-root", default=None)
    df.add_argument("--unity-binary", default="")
    df.add_argument("--no-compile-check", action="store_true")
    df.add_argument("--keep-workspaces", action="store_true")

    rs = sub.add_parser("resume")
    rs.add_argument("--state", required=True)
    rs.add_argument("--continue", dest="continue_run",
                    action="store_true",
                    help="re-execute pending suites in the recorded run; "
                         "completed suites with verified hashes are never "
                         "rerun")
    rs.add_argument("--unity-binary", default="",
                    help="explicitly re-authorize the Unity binary for a "
                         "resumed run; required when the recorded path is "
                         "not a Hub-installed editor binary")

    vr = sub.add_parser("verify")
    vr.add_argument("--evidence", required=True)

    cl = sub.add_parser("cleanup")
    cl.add_argument("--state", required=True)
    return p.parse_args(argv)


def _run_compile_check(runner: Runner, worktree, log_path, name):
    """Optional pre-flight compile pass (the only place -quit is legal).

    Returns (ok, record) — the caller inspects record.termination_reason
    to distinguish a genuine compile failure from a cancellation.
    """
    project_path = pathlib.Path(worktree) / runner.plan.project
    argv = build_compile_command(runner.binary.path, project_path, log_path,
                                 graphics=False)
    evidence.write_json(runner.output / f"compile-{name}-command.json",
                        {"argv": argv, "utc": _utcnow(),
                         "cwd": str(worktree)})
    proc, record = runner.supervisor.launch(argv, cwd=worktree)
    record = runner.supervisor.monitor(proc, record, log_path,
                                       wall_timeout=1800.0,
                                       silence_timeout=600.0,
                                       cancel_checker=runner.cancel_checker)
    evidence.write_json(runner.output / f"compile-{name}-process.json",
                        record.to_dict())
    report = log_parser.UnityLogParser().parse(log_path)
    ok = (not report.has_compile_error and not report.has_crash
          and not report.has_build_marker and not report.has_abort
          and record.termination_reason in (
              TerminationReason.NONE.value, TerminationReason.EXITED.value)
          and isinstance(record.exit_code, int) and record.exit_code == 0)
    return ok, record


def main(argv=None) -> int:
    try:
        args = _parse_args(argv or sys.argv[1:])
    except SystemExit as exc:
        # argparse exits 2 on usage errors — collides with the
        # test-failure exit code, so remap it to the bad-plan bucket.
        if exc.code == 0:
            raise
        return EXIT_BAD_PLAN
    _install_signal_handlers()
    # A previous in-process invocation may have left the flag set.
    _CANCELLED["flag"] = False
    try:
        if args.cmd == "plan":
            try:
                plan_loader.load_plan(args.plan)
            except plan_loader.PlanError as exc:
                print(f"invalid plan: {exc}", file=sys.stderr)
                return EXIT_BAD_PLAN
            print("plan valid")
            return EXIT_OK
        if args.cmd == "dry-run":
            try:
                plan = plan_loader.load_plan(args.plan)
            except plan_loader.PlanError as exc:
                print(f"invalid plan: {exc}", file=sys.stderr)
                return EXIT_BAD_PLAN
            project = args.project or plan.project
            for s in plan.suites:
                argv = build_test_command(
                    "<UNITY_BINARY>", f"<worktree>/{project}",
                    s.platform.value, s.test_filter, "<out>/results.xml",
                    "<out>/unity.log", s.graphics)
                print(" ".join(argv))
            return EXIT_OK
        if args.cmd == "verify":
            try:
                report = verify_evidence(args.evidence)
            except Exception as exc:
                print(f"verify failed: {exc}", file=sys.stderr)
                return EXIT_VERIFY_FAIL
            print(json.dumps(report, indent=2, sort_keys=True))
            return EXIT_OK if report["ok"] else EXIT_VERIFY_FAIL
        if args.cmd == "resume":
            return _cmd_resume(args)
        if args.cmd == "cleanup":
            return _cmd_cleanup(args)
        if args.cmd == "run":
            return _cmd_run(args, differential=False)
        if args.cmd == "differential":
            return _cmd_run(args, differential=True)
    except plan_loader.PlanError as exc:
        print(f"invalid plan: {exc}", file=sys.stderr)
        return EXIT_BAD_PLAN
    except UnityResolutionError as exc:
        print(f"unity resolution failed: {exc}", file=sys.stderr)
        return EXIT_INFRA
    except Exception:
        import traceback
        traceback.print_exc()
        return EXIT_INFRA
    return EXIT_INFRA


def _load_prior_result(output, dir_name, state=None):
    """Reload a completed suite's result.json for a resumed run.

    The file is trusted only when the SHA-256 recorded in state matches —
    a tampered result.json returns None so the suite is re-executed
    instead of laundered into a fresh manifest.
    """
    p = pathlib.Path(output) / "suites" / dir_name / "result.json"
    if not p.is_file():
        return None
    if state is not None:
        expected = ((state.data.get("suites", {}) or {})
                    .get(dir_name, {}) or {}).get("resultSha256") or ""
        # An absent pin is not an absence of suspicion: unpinned
        # evidence is never laundered into a fresh manifest — the suite
        # is re-executed instead.
        if not expected or evidence.sha256_file(p) != expected:
            return None
    try:
        return SuiteResult.from_dict(
            json.loads(p.read_text(encoding="utf-8")))
    except (ValueError, KeyError, OSError, TypeError):
        return None


def _execute_plan(runner, resolved, differential, pending_dirnames=None,
                  results=None):
    """Compile check → per-suite execution → differential merge.

    When ``pending_dirnames`` is given (resume --continue), only those
    recorded suite dirs are executed; completed ones are reloaded from
    verified evidence — never silently rerun.

    Returns (exit_codes, merged_diff, fatal_verdict); ``results`` is
    filled in-place so partial results survive a mid-run cancellation.
    """
    if results is None:
        results = {}
    diffs = []
    exit_codes = []
    nothing_pending = (pending_dirnames is not None
                       and not pending_dirnames)
    for name, info in resolved.items():
        wt = info["worktree"]
        if runner.compile_check and not nothing_pending:
            runner.state.transition(RunPhase.COMPILING, _utcnow())
            clog = runner.output / f"compile-{name}.log"
            ok, compile_record = _run_compile_check(
                runner, wt, clog, name)
            if _cancelled() or compile_record.termination_reason == \
                    TerminationReason.CANCELLED.value:
                raise KeyboardInterrupt
            if not ok:
                for suite in runner.plan.suites:
                    dir_name = _suite_dir_name(name, suite.suite_id)
                    if (pending_dirnames is not None
                            and dir_name not in pending_dirnames):
                        # Completed suites keep their verified verdict —
                        # a resumed compile failure must not relabel them.
                        prior = _load_prior_result(
                            runner.output, dir_name, runner.state)
                        if prior is not None:
                            results[f"{name}:{suite.suite_id}"] = prior
                            if suite.required:
                                exit_codes.append(
                                    _status_exit(prior.status))
                            continue
                    r = SuiteResult(
                        suite_id=suite.suite_id, revision=info["sha"],
                        status=RunStatus.COMPILE_FAILURE,
                        detail="compile check failed",
                        platform=suite.platform.value,
                        graphics=suite.graphics)
                    results[f"{name}:{suite.suite_id}"] = r
                    suite_dir = (runner.output / "suites" / dir_name)
                    runner._write_suite_evidence(suite_dir, r)
                    # Pin the verdict in state too — a compile-failure
                    # result.json without a recorded hash is exactly the
                    # laundering lane resume --continue must not reopen.
                    rj = suite_dir / "result.json"
                    srec = runner.state.suite(dir_name)
                    srec.update({
                        "status": r.status.value,
                        "resultPath": str(rj),
                        "resultSha256": evidence.sha256_file(rj)
                        if rj.is_file() else ""})
                    runner.state.save()
                    if suite.required:
                        exit_codes.append(EXIT_INFRA)
                # a compile failure with only optional suites is still an
                # infrastructure event — never a silent exit 0.
                if not exit_codes:
                    exit_codes.append(EXIT_INFRA)
                return exit_codes, None, "COMPILE_FAILURE"
            runner.state.transition(RunPhase.COMPILED, _utcnow())
        for suite in runner.plan.suites:
            if _cancelled():
                raise KeyboardInterrupt
            dir_name = _suite_dir_name(name, suite.suite_id)
            if (pending_dirnames is not None
                    and dir_name not in pending_dirnames):
                prior = _load_prior_result(runner.output, dir_name,
                                           runner.state)
                if prior is not None:
                    results[f"{name}:{suite.suite_id}"] = prior
                    if suite.required:
                        exit_codes.append(_status_exit(prior.status))
                    continue
            r = runner.execute_suite(name, wt, info["sha"], suite)
            results[f"{name}:{suite.suite_id}"] = r
            if suite.required:
                exit_codes.append(_status_exit(r.status))
            # Cancellation mid-suite must end the whole run as CANCELLED —
            # including on the final suite.
            if _cancelled() or r.status == RunStatus.CANCELLED:
                raise KeyboardInterrupt
    merged_diff = None
    if differential:
        runner.state.transition(RunPhase.DIFFERENTIAL_READY, _utcnow())
        engine = DifferentialEngine()
        for suite in runner.plan.suites:
            base_r = results[f"base:{suite.suite_id}"]
            cand_r = results[f"candidate:{suite.suite_id}"]
            d = engine.compare(base_r, cand_r,
                               runner.env_for("base", suite),
                               runner.env_for("candidate", suite),
                               suite.duration_regression_factor)
            diffs.append(d)
            if d.regression_detected:
                exit_codes.append(EXIT_REGRESSION)
            if d.infra_mismatch:
                # A divergent comparison environment (e.g. the candidate
                # bumped ProjectVersion.txt) makes the whole differential
                # non-evidence — it must gate the run, not just be logged.
                exit_codes.append(EXIT_INFRA)
            if any(e.classification == DiffClass.MISSING_IN_CANDIDATE
                   and e.detail for e in d.entries):
                # A base-failing test that vanished in the candidate is
                # unresolved evidence loss — even on an optional suite it
                # must not read as a clean PASS.
                exit_codes.append(EXIT_REGRESSION)
        merged_diff = {
            "entries": [e.to_dict() for d in diffs for e in d.entries],
            "unresolvedFailures": sorted({f for d in diffs
                                          for f in d.unresolved_failures}),
            "regressionDetected": any(d.regression_detected for d in diffs),
            "zeroNewFailureDelta": all(d.zero_new_failure_delta
                                       for d in diffs),
            "infraMismatch": any(d.infra_mismatch for d in diffs),
        }
        evidence.write_json(runner.output / "differential" / "result.json",
                            merged_diff)
        _write_diff_md(runner.output / "differential" / "result.md",
                       merged_diff)
    return exit_codes, merged_diff, None


def _drive(runner, resolved, differential, pending_dirnames=None) -> int:
    """Execute the plan, decide the verdict, finalize, release the lock."""
    results = {}
    try:
        exit_codes, merged_diff, fatal = _execute_plan(
            runner, resolved, differential, pending_dirnames, results)
        if fatal:
            verdict, terminal = fatal, RunPhase.FAILED
        elif any(c == EXIT_REGRESSION for c in exit_codes):
            verdict, terminal = "REGRESSION", RunPhase.FAILED
        elif any(c != 0 for c in exit_codes):
            has_unresolved = (merged_diff or {}).get("unresolvedFailures")
            if any(r.status == RunStatus.COMPILE_FAILURE
                   for r in results.values()):
                # A resumed run that replays a recorded compile failure
                # keeps the precise verdict, not a generic FAILURE.
                verdict = "COMPILE_FAILURE"
            elif has_unresolved:
                verdict = "UNRESOLVED_FAILURES"
            else:
                verdict = "FAILURE"
            terminal = RunPhase.FAILED
        else:
            verdict, terminal = "PASS", RunPhase.COMPLETED
        try:
            runner.finalize(results, diff=merged_diff, verdict=verdict,
                            terminal=terminal)
        finally:
            runner.release_lock()
        return _worst_exit(exit_codes)
    except KeyboardInterrupt:
        try:
            runner.finalize(results, verdict="CANCELLED",
                            terminal=RunPhase.CANCELLED)
        finally:
            runner.release_lock()
        return EXIT_TIMEOUT_CRASH
    except Exception:
        try:
            runner.finalize(results, verdict="INFRA_ERROR",
                            terminal=RunPhase.FAILED)
        finally:
            runner.release_lock()
        raise


def _cmd_run(args, differential: bool) -> int:
    try:
        runner = Runner(args.repo, args.plan, args.output,
                        test_root=args.test_root,
                        unity_binary=args.unity_binary,
                        compile_check=not args.no_compile_check,
                        keep_workspaces=args.keep_workspaces)
    except ws_mod.WorkspaceError as exc:
        print(f"workspace error: {exc}", file=sys.stderr)
        return EXIT_INFRA
    revisions = {"candidate": args.candidate}
    if differential:
        revisions = {"base": args.base, "candidate": args.candidate}
    try:
        resolved = runner.prepare(revisions)
    except LockConflict as exc:
        runner.abort()
        print(f"lock conflict: {exc}", file=sys.stderr)
        return EXIT_LOCK
    except (plan_loader.PlanError,) as exc:
        runner.abort()
        print(f"invalid plan: {exc}", file=sys.stderr)
        return EXIT_BAD_PLAN
    except ws_mod.WorkspaceError as exc:
        runner.abort()
        print(f"workspace error: {exc}", file=sys.stderr)
        return EXIT_INFRA
    except Exception:
        # Any other prepare failure (UnityResolutionError included) still
        # owes the lock + already-created worktrees back to the system.
        runner.abort()
        raise
    return _drive(runner, resolved, differential)


def _write_diff_md(path, merged: dict) -> None:
    lines = ["# Differential result", "",
             f"regressionDetected: {merged['regressionDetected']}",
             f"zeroNewFailureDelta: {merged['zeroNewFailureDelta']}",
             f"infraMismatch: {merged['infraMismatch']}", ""]
    if merged["unresolvedFailures"]:
        lines.append("Unresolved failures (not a regression PASS):")
        for f in merged["unresolvedFailures"]:
            lines.append(f"- `{f}`")
        lines.append("")
    lines.append("| classification | suite | subject | detail |")
    lines.append("|---|---|---|---|")
    for e in merged["entries"]:
        lines.append(f"| {e['classification']} | {e['suiteId']} | "
                     f"`{e['subject']}` | {e['detail']} |")
    lines.append("")
    pathlib.Path(path).parent.mkdir(parents=True, exist_ok=True)
    pathlib.Path(path).write_text("\n".join(lines), encoding="utf-8")


def _cmd_resume(args) -> int:
    try:
        report = resume_mod.load_and_verify(args.state)
    except resume_mod.ResumeError as exc:
        print(f"resume failed: {exc}", file=sys.stderr)
        return EXIT_INFRA
    out = {
        "state": str(pathlib.Path(args.state).resolve()),
        "phase": report["state"].data.get("phase"),
        "pendingSuites": report["pending"],
        "skippedCompletedSuites": report["skipped"],
        "liveProcesses": report["liveProcesses"],
        "problems": report["problems"],
    }
    print(json.dumps(out, indent=2, sort_keys=True))
    if report["problems"]:
        return EXIT_INFRA
    if report["liveProcesses"]:
        print("note: live owned processes still running; resume after they "
              "finish or kill them first", file=sys.stderr)
    if not args.continue_run:
        return EXIT_OK
    return _resume_continue(args, report)


def _recorded_unity_path(state: dict, explicit: str):
    """Unity binary for a resumed run.

    The recorded path is trusted only when it resolves to exactly the
    Unity Hub binary for the recorded version — two attacker-controlled
    state fields can never be bound to each other. Anything else (a fake
    binary in tests, a shaped-path plant) requires the operator to pass
    ``--unity-binary`` explicitly.
    """
    unity = state.get("unity")
    unity = unity if isinstance(unity, dict) else {}
    recorded_path = unity.get("path") or ""
    recorded_ver = unity.get("version") or ""
    if not isinstance(recorded_path, str) \
            or not isinstance(recorded_ver, str):
        recorded_path, recorded_ver = "", ""
    if explicit:
        return explicit, None
    err = (f"recorded unity.path {recorded_path!r} is not the "
           f"Hub-installed binary for version {recorded_ver!r}; "
           f"re-pass it explicitly with --unity-binary")
    if not (recorded_path and recorded_ver
            and unity_command.UNITY_VERSION_RE.match(recorded_ver)):
        return None, err
    expected = pathlib.Path(unity_command.UNITY_BINARY_TEMPLATE.format(
        version=recorded_ver))
    try:
        if pathlib.Path(recorded_path).resolve() != expected.resolve():
            return None, err
    except OSError:
        return None, err
    return recorded_path, None


def _bound_lock_paths(state: dict, repo_recorded: str) -> list:
    """Lock files that could belong to this run.

    The recorded ``lockPath`` plus EVERY ``*.lock`` inside the
    repository's shared ``uto-locks`` directory. Binding is proven by
    lock *content* (runId+repo) downstream — never by filename — so a
    forged state that omits or falsifies ``lockPath``/``project``
    cannot make the candidate list empty and waive the liveness gate.

    Returns ``(paths, enumeration_failed)``: when the shared lock dir
    cannot be enumerated at all, callers must fail closed — the absence
    of candidates is not proof that no bound live lock exists.
    """
    paths = []
    recorded = state.get("lockPath") or ""
    if isinstance(recorded, str) and recorded:
        paths.append(pathlib.Path(recorded))
    if not repo_recorded:
        return paths, False
    try:
        lock_dir = FileLock.lock_dir(pathlib.Path(repo_recorded))
    except LockConflict:
        return paths, True
    try:
        # os.scandir, not Path.glob — glob swallows PermissionError and
        # returns an empty list, which would look exactly like "no locks
        # present" and silently waive the liveness gate.
        with os.scandir(lock_dir) as it:
            names = [e.name for e in it]
    except FileNotFoundError:
        return paths, False  # no lock dir yet → genuinely no locks
    except OSError:
        return paths, True
    paths.extend(lock_dir / n for n in sorted(names) if n.endswith(".lock"))
    return paths, False


def _lock_bound_to_run(lock_data, run_id: str, repo_recorded: str) -> bool:
    """True when the lock's own content names this run and repository."""
    if not isinstance(lock_data, dict):
        return False
    try:
        lock_repo = pathlib.Path(lock_data.get("repo") or "").resolve()
    except OSError:
        return False
    return (lock_data.get("runId") == run_id
            and lock_repo == pathlib.Path(repo_recorded).resolve())


def _live_lock_problem(state: dict, repo_recorded: str,
                       run_id: str) -> str:
    """Refusal message when a lock bound to this run is held live.

    Shared by ``cleanup`` and ``resume --continue``: both mutate or
    remove the run's recorded paths, so both must refuse while the run
    can still be alive — ``liveProcesses`` only covers the RUNNING-suite
    window, not compile checks or phase transitions.

    Fail-closed: when recorded workspaces exist but the lock dir cannot
    be enumerated, or an existing candidate cannot be read, the run's
    liveness cannot be disproven — refuse rather than mutate.
    """
    candidates, enum_failed = _bound_lock_paths(state, repo_recorded)
    has_workspaces = bool(state.get("workspaces"))
    if enum_failed and has_workspaces:
        return ("cannot enumerate the repository lock dir for "
                f"{repo_recorded} — cannot prove run {run_id} is not "
                f"live; refusing to mutate")
    for lp in candidates:
        lock = FileLock(lp)
        try:
            if not lock.path.exists():
                continue
        except OSError:
            continue
        try:
            data = lock.read()
        except LockConflict:
            # Unreadable entry: corrupt residue older than the grace
            # window is provably not a live lock; anything else cannot
            # disprove liveness — refuse while workspaces are at stake.
            try:
                stale = lock.is_stale()
            except LockConflict:
                stale = False
            if not stale and has_workspaces:
                return (f"lock candidate {lock.path} is unreadable and "
                        f"not provably stale — cannot prove run "
                        f"{run_id} is not live; refusing to mutate")
            continue
        if not _lock_bound_to_run(data, run_id, repo_recorded):
            continue
        try:
            if not lock.is_stale():
                return (f"run {run_id} still holds a live lock at "
                        f"{lock.path} — refusing to mutate an active run")
        except LockConflict:
            continue
    return ""


def _resume_continue(args, report) -> int:
    """Re-execute pending suites of an interrupted run (MM-15).

    The run is re-bound to its recorded plan hash, exact SHAs, repo and
    Unity binary; leftover worktrees of the interrupted run are removed
    and recreated at the recorded SHAs; only pending suites execute —
    completed suites reload verified evidence.
    """
    state = report["state"].data
    if report["liveProcesses"]:
        print("refusing --continue: owned processes still running",
              file=sys.stderr)
        return EXIT_INFRA
    for field in ("repo", "planPath", "outputDir", "runId", "testRoot",
                  "lockPath"):
        if state.get(field) is not None and not isinstance(
                state.get(field), str):
            print(f"refusing --continue: state field {field} is not a "
                  f"string — malformed state", file=sys.stderr)
            return EXIT_INFRA
    repo = state.get("repo") or ""
    plan_path = state.get("planPath") or ""
    output = state.get("outputDir") or ""
    run_id = state.get("runId") or ""
    if not repo or not plan_path or not output \
            or not pathlib.Path(plan_path).is_file():
        print("refusing --continue: state lacks repo/planPath/outputDir",
              file=sys.stderr)
        return EXIT_INFRA
    if not re.fullmatch(r"uto-\d{8}T\d{6}Z-[0-9a-f]{6}", run_id):
        print(f"refusing --continue: runId {run_id!r} is not a "
              f"recognizable orchestrator run", file=sys.stderr)
        return EXIT_INFRA
    if not (state.get("planSha256") or ""):
        print("refusing --continue: state has no planSha256 to bind to",
              file=sys.stderr)
        return EXIT_INFRA
    raw_revisions = state.get("revisions")
    raw_workspaces = state.get("workspaces")
    if not isinstance(raw_revisions, dict) \
            or not isinstance(raw_workspaces, dict):
        print("refusing --continue: revisions/workspaces are not "
              "mappings — malformed state", file=sys.stderr)
        return EXIT_INFRA
    # A genuine post-prepare state records one workspace per revision.
    # A forged state could append a rogue revision name and get an
    # attacker-chosen SHA executed inside this run's evidence dir —
    # require the sets to match exactly.
    if set(raw_revisions) != set(raw_workspaces):
        print("refusing --continue: revisions/workspaces mismatch — "
              "state is incomplete or forged", file=sys.stderr)
        return EXIT_INFRA
    revisions = {}
    for n, r in raw_revisions.items():
        sha = r.get("sha", "") if isinstance(r, dict) else ""
        revisions[n] = sha if isinstance(sha, str) else ""
    if not revisions or any(not s for s in revisions.values()):
        print("refusing --continue: no recorded revisions", file=sys.stderr)
        return EXIT_INFRA
    binary_path, err = _recorded_unity_path(
        state, getattr(args, "unity_binary", "") or "")
    if err:
        print(f"refusing --continue: {err}", file=sys.stderr)
        return EXIT_INFRA
    # outputDir is bound to the state file's own directory — a forged
    # state must not redirect manifest/state writes into a foreign run
    # dir or arbitrary location.
    if (pathlib.Path(output).resolve()
            != pathlib.Path(args.state).resolve().parent):
        print("refusing --continue: outputDir is not the directory "
              "containing the state file", file=sys.stderr)
        return EXIT_INFRA
    test_root_raw = state.get("testRoot") or ""
    if not test_root_raw:
        print("refusing --continue: state has no testRoot — recorded "
              "workspaces cannot be re-bound", file=sys.stderr)
        return EXIT_INFRA
    test_root = pathlib.Path(test_root_raw).resolve()
    # Liveness gate BEFORE any mutation: the recorded/recomputed run
    # lock being held live means the run is active even when no suite is
    # in RUNNING state (compile check, finalize, phase gaps).
    problem = _live_lock_problem(state, repo, run_id)
    if problem:
        print(f"refusing --continue: {problem}", file=sys.stderr)
        return EXIT_INFRA
    # Leftover worktrees of this exact run (crashed mid-flight, or
    # --keep-workspaces) occupy the recorded paths — remove them through
    # the same shape+repo binding cleanup uses, then recreate fresh.
    repo_p = pathlib.Path(repo).resolve()
    try:
        stale_mgr = ws_mod.GitWorkspaceManager(repo_p, test_root)
    except ws_mod.WorkspaceError as exc:
        print(f"refusing --continue: {exc}", file=sys.stderr)
        return EXIT_INFRA
    stale_mgr.prune()  # drop registrations whose dirs already vanished
    for name, wt in raw_workspaces.items():
        if not isinstance(wt, str) or not wt:
            print(f"refusing --continue: workspace {name!r} is not a "
                  f"path", file=sys.stderr)
            return EXIT_INFRA
        p = pathlib.Path(wt).resolve()
        if not p.exists():
            continue
        if (p.parent.name != run_id or p.parent.parent != test_root
                or p.name != name):
            print(f"refusing --continue: recorded workspace {p} "
                  f"does not match run namespace", file=sys.stderr)
            return EXIT_INFRA
        if _worktree_repo(p) != repo_p:
            print(f"refusing --continue: workspace {p} does not "
                  f"belong to {repo_p}", file=sys.stderr)
            return EXIT_INFRA
        inv = (pathlib.Path(output).parent
               / f"{pathlib.Path(output).name}-cleanup")
        try:
            stale_mgr.mark_owned(p)
            stale_mgr.remove_worktree(p, archive_dir=inv)
        except (ws_mod.WorkspaceError, OSError) as exc:
            print(f"refusing --continue: cannot clear leftover "
                  f"workspace {p}: {exc}", file=sys.stderr)
            return EXIT_INFRA
    try:
        runner = Runner(
            repo, plan_path, output,
            test_root=str(test_root),
            unity_binary=binary_path,
            compile_check=bool(state.get("compileCheck", True)),
            keep_workspaces=bool(state.get("keepWorkspaces", False)),
            run_id=run_id, resume_state=True)
    except ws_mod.WorkspaceError as exc:
        print(f"refusing --continue: {exc}", file=sys.stderr)
        return EXIT_INFRA
    try:
        resolved = runner.prepare(revisions)
    except LockConflict as exc:
        runner.abort()
        print(f"lock conflict: {exc}", file=sys.stderr)
        return EXIT_LOCK
    except (plan_loader.PlanError,) as exc:
        runner.abort()
        print(f"invalid plan: {exc}", file=sys.stderr)
        return EXIT_BAD_PLAN
    except ws_mod.WorkspaceError as exc:
        runner.abort()
        print(f"workspace error: {exc}", file=sys.stderr)
        return EXIT_INFRA
    except Exception:
        runner.abort()
        raise
    pending = set(report["pending"])
    return _drive(runner, resolved, differential=len(revisions) > 1,
                  pending_dirnames=pending)


def _worktree_repo(worktree: pathlib.Path):
    """Resolve the repository a worktree belongs to via
    ``git rev-parse --git-common-dir`` — correct for linked worktrees and
    submodules (unlike ``.git``-file parent arithmetic)."""
    try:
        out = subprocess.run(
            ["git", "-C", str(worktree), "rev-parse", "--git-common-dir"],
            stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
            text=True)
    except OSError:
        return None
    if out.returncode != 0:
        return None
    common = pathlib.Path(out.stdout.strip())
    if not common.is_absolute():
        common = (worktree / common).resolve()
    # resolve(): macOS /var→/private/var and friends must not make the
    # same repository compare unequal to itself.
    return common.parent.resolve()  # <repo>/.git → <repo>


def _cmd_cleanup(args) -> int:
    """Remove only what a recorded run provably created.

    The state file is untrusted input: every path must match the
    ``testRoot/<runId>/<name>`` shape, its worktree gitdir must resolve
    to the recorded repository, and the recorded runId must carry the
    orchestrator's ``uto-`` prefix. A lock file is removed only when its
    own content binds it to this run (or, for unreadable locks, when the
    path recomputes to exactly this repo+project's lock).
    """
    state_path = pathlib.Path(args.state)
    store = JsonStateStore(state_path)
    try:
        state = store.load()
    except Exception as exc:
        print(f"cannot load state: {exc}", file=sys.stderr)
        return EXIT_INFRA
    if not isinstance(state, dict):
        print("state file is not a JSON object — refusing cleanup",
              file=sys.stderr)
        return EXIT_INFRA
    for field in ("testRoot", "runId", "repo", "outputDir", "lockPath"):
        if state.get(field) is not None and not isinstance(
                state.get(field), str):
            print(f"state field {field} is not a string — refusing "
                  f"cleanup", file=sys.stderr)
            return EXIT_INFRA
    test_root = state.get("testRoot") or ""
    run_id = state.get("runId") or ""
    repo_recorded = state.get("repo") or ""
    # Strict run-id shape: `uto-<UTC>-<6 hex>`. A loose prefix check would
    # let a forged state name any directory "uto-*" as its run namespace.
    # A missing repo likewise waives the ownership binding — refuse both.
    if (not test_root or not repo_recorded or not re.fullmatch(
            r"uto-\d{8}T\d{6}Z-[0-9a-f]{6}", run_id)):
        print("state lacks testRoot/runId/repo — refusing cleanup of "
              "unverifiable paths", file=sys.stderr)
        return EXIT_INFRA
    test_root_p = pathlib.Path(test_root).resolve()
    workspaces = state.get("workspaces", {})
    if not isinstance(workspaces, dict):
        print("state workspaces is not a mapping — refusing cleanup",
              file=sys.stderr)
        return EXIT_INFRA
    # Cleanup artifacts go OUTSIDE the run dir: a finalized run dir is
    # manifest-sealed, and post-manifest writes would fail verify later.
    # The location derives from the state file's own directory — the
    # recorded outputDir is untrusted and must not redirect receipts.
    state_dir = state_path.resolve().parent
    inv_dir = state_dir.parent / f"{state_dir.name}-cleanup"

    # Liveness gate: a lock bound to this run and held by a live process
    # means the run is active — deleting its worktrees mid-flight is
    # operator error, not cleanup. Both the recorded lockPath and the
    # recomputed repo+project default are checked, so a state that omits
    # lockPath cannot waive the gate.
    problem = _live_lock_problem(state, repo_recorded, run_id)
    if problem:
        print(f"refused: {problem}", file=sys.stderr)
        return EXIT_INFRA
    removed = []
    for name, wt in workspaces.items():
        if not isinstance(wt, str) or not wt:
            print(f"refused: workspace entry {name!r} is not a path",
                  file=sys.stderr)
            return EXIT_INFRA
        p = pathlib.Path(wt).resolve()
        if not p.exists():
            continue
        # Shape check: p must be exactly <testRoot>/<runId>/<name>.
        if (p.parent.name != run_id or p.parent.parent != test_root_p
                or p.name != name):
            print(f"refused: {p} does not match recorded run shape",
                  file=sys.stderr)
            return EXIT_INFRA
        # Repo binding: the worktree's own gitdir must resolve to the
        # repository recorded by the run.
        repo = _worktree_repo(p)
        if repo is None:
            print(f"refused: {p} is not a resolvable git worktree",
                  file=sys.stderr)
            return EXIT_INFRA
        if repo != pathlib.Path(repo_recorded).resolve():
            print(f"refused: {p} belongs to {repo}, not "
                  f"{repo_recorded}", file=sys.stderr)
            return EXIT_INFRA
        try:
            manager = ws_mod.GitWorkspaceManager(repo, test_root_p)
            manager.mark_owned(p)
            manager.remove_worktree(p, archive_dir=inv_dir)
            removed.append(str(p))
        except (ws_mod.WorkspaceError, OSError) as exc:
            print(f"refused: {exc}", file=sys.stderr)
            return EXIT_INFRA
    # Remove the now-empty run namespace dir (never recursive).
    run_ns = test_root_p / run_id
    try:
        run_ns.rmdir()
    except OSError:
        pass
    # Release only locks whose own content names this run+repo — the
    # candidate list covers every *.lock in the repo's shared lock dir,
    # so no state field can waive or redirect the binding. An unreadable
    # file can never prove ownership and is left for the lock manager's
    # own stale recovery.
    for lp in _bound_lock_paths(state, repo_recorded)[0]:
        lock = FileLock(lp)
        try:
            if not lock.path.exists():
                continue
        except OSError:
            continue
        try:
            lock_data = lock.read()
        except LockConflict:
            lock_data = None
        if not _lock_bound_to_run(lock_data, run_id, repo_recorded):
            continue  # foreign or unproven — never touched
        try:
            if lock.is_stale():
                lock.recover_stale(inv_dir)
        except (LockConflict, OSError):
            pass
    print(json.dumps({"removed": removed}, indent=2))
    return EXIT_OK


if __name__ == "__main__":
    raise SystemExit(main())
