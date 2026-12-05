"""Resume support: verify a recorded run state before continuing.

A completed suite is never silently rerun; a suite interrupted mid-flight is
rerun only after its partial XML is rejected and recorded. ``load_and_verify``
re-binds the state to its plan, revisions and Unity before trusting anything.
"""
from __future__ import annotations

import pathlib

from .evidence import sha256_file
from .locking import pid_alive, pid_start_time
from .models import RunPhase, RunStatus
from .state import JsonStateStore, StateError
from . import workspace as ws_mod
from . import plan_loader


class ResumeError(RuntimeError):
    pass


def _hash_check(sid: str, s: dict, report: dict) -> bool:
    ok = True
    for field, key in (("xmlSha256", "xmlPath"), ("logSha256", "logPath"),
                       ("resultSha256", "resultPath")):
        p = s.get(key)
        expected = s.get(field)
        if p and expected:
            # is_file() is S_ISREG — a FIFO or device named here can never
            # wedge the hash read.
            actual = sha256_file(p) if pathlib.Path(p).is_file() \
                else "<missing>"
            if actual != expected:
                ok = False
                report["problems"].append(
                    f"{sid}: {key} hash mismatch "
                    f"({expected[:12]}… != {actual[:12]}…)")
    return ok


def _verify_binding(state: dict, report: dict) -> None:
    """MM-15: candidate/base SHA, plan hash and Unity version must still
    match what the run recorded — otherwise 'resume' would bless a state
    that belongs to different inputs."""
    plan_path = state.get("planPath") or ""
    recorded_sha = state.get("planSha256") or ""
    if recorded_sha:
        if plan_path and pathlib.Path(plan_path).is_file():
            try:
                actual = plan_loader.plan_sha256(
                    pathlib.Path(plan_path).read_text(encoding="utf-8"))
            except (OSError, ValueError) as exc:
                report["problems"].append(
                    f"plan {plan_path} unreadable/invalid: {exc}")
            else:
                if actual != recorded_sha:
                    report["problems"].append(
                        f"plan file changed since the run "
                        f"({actual[:12]}… != {recorded_sha[:12]}…)")
        else:
            report["problems"].append(
                f"plan file {plan_path!r} missing — cannot verify binding")
    revisions = state.get("revisions", {})
    workspaces = state.get("workspaces", {})
    if not isinstance(revisions, dict) or not isinstance(workspaces, dict):
        report["problems"].append(
            "revisions/workspaces are not mappings — malformed state")
        return
    for name, rev in revisions.items():
        expected = rev.get("sha", "") if isinstance(rev, dict) else ""
        wt = workspaces.get(name)
        if not expected or not wt:
            continue
        p = pathlib.Path(wt)
        if not p.exists():
            continue  # disposable worktree already cleaned — nothing to check
        try:
            head = ws_mod.git_stdout(p, "rev-parse", "HEAD")
        except ws_mod.WorkspaceError as exc:
            report["problems"].append(
                f"{name}: cannot verify worktree HEAD: {exc}")
            continue
        if head.lower() != expected.lower():
            report["problems"].append(
                f"{name}: worktree HEAD {head[:12]}… != recorded "
                f"{expected[:12]}…")
    unity = state.get("unity") or {}
    binary = unity.get("path") or ""
    if binary and not pathlib.Path(binary).is_file():
        report["problems"].append(
            f"recorded Unity binary missing: {binary}")
    # The recorded Unity version must still be provable: format-check it,
    # and when a surviving worktree exists its ProjectVersion must agree —
    # a swapped binary at the same path cannot slip through.
    rec_version = unity.get("version") or ""
    if rec_version:
        from .unity_command import UNITY_VERSION_RE, read_project_version
        if not UNITY_VERSION_RE.match(rec_version):
            report["problems"].append(
                f"recorded Unity version {rec_version!r} malformed")
        else:
            project_rel = state.get("project") or "UnityProject"
            for name, wt in workspaces.items():
                p = pathlib.Path(wt)
                if not p.exists():
                    continue
                try:
                    actual_v = read_project_version(p / project_rel)
                except Exception as exc:
                    report["problems"].append(
                        f"{name}: cannot verify project version: {exc}")
                    continue
                if actual_v != rec_version:
                    report["problems"].append(
                        f"{name}: project version {actual_v} != "
                        f"recorded Unity {rec_version}")


def load_and_verify(state_path) -> dict:
    """Load state.json and verify binding data. Returns a resume report:
    {state, pending, skipped, problems, liveProcesses, completed}."""
    store = JsonStateStore(state_path)
    try:
        state = store.load()
    except StateError as exc:
        raise ResumeError(str(exc))
    if not isinstance(state, dict):
        raise ResumeError("state file is not a JSON object")
    report = {"state": store, "pending": [], "skipped": [], "problems": [],
              "liveProcesses": [], "completed": []}
    if state.get("phase") == RunPhase.COMPLETED.value:
        report["problems"].append("run already in terminal phase "
                                  "COMPLETED — nothing to resume")
    # CANCELLED and FAILED runs are resumable: pending suites continue,
    # completed suites stay hash-pinned.
    _verify_binding(state, report)
    # verify raw evidence hashes recorded for finished suites
    suites = state.get("suites", {})
    if not isinstance(suites, dict):
        report["problems"].append("state 'suites' is not an object")
        return report
    for sid, s in suites.items():
        if not isinstance(s, dict):
            report["problems"].append(f"{sid}: suite record malformed")
            continue
        status = s.get("status", "")
        if status == "RUNNING":
            try:
                pid = int(s.get("pid") or -1)
            except (TypeError, ValueError):
                pid = -1
            # processStartPs stores the `ps lstart` string captured at
            # launch; an empty value means the state predates the field —
            # treat as not-live rather than trusting a mismatched format.
            start_ps = s.get("processStartPs") or ""
            if (pid_alive(pid) and start_ps
                    and pid_start_time(pid) == start_ps):
                report["liveProcesses"].append(
                    {"suiteId": sid, "pid": pid})
                report["pending"].append(sid)
            else:
                s["status"] = RunStatus.PROCESS_LOST.value
                report["pending"].append(sid)
        elif status:
            # Any recorded terminal status means the suite finished —
            # TIMEOUT/CRASH/INFRA_ERROR are outcomes, not pending work.
            if _hash_check(sid, s, report):
                report["skipped"].append(sid)
                report["completed"].append(sid)
            else:
                report["pending"].append(sid)
        else:
            report["pending"].append(sid)
    return report
