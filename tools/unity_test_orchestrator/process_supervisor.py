"""Owned-process supervision: new session, bounded polling, owned-group kill.

A Unity (or fake-Unity) child is launched with ``start_new_session=True`` so
it never dies with a short parent shell and can be signalled as one group.
Timeouts signal only the owned process group — never a process name.
"""
from __future__ import annotations

import datetime
import os
import pathlib
import signal
import subprocess
import time
from dataclasses import dataclass, field

from .locking import pid_alive
from .models import TerminationReason

POLL_MIN = 0.1
POLL_MAX = 1.0
TERM_GRACE_SECONDS = 15.0


def _utcnow() -> str:
    return datetime.datetime.now(datetime.timezone.utc).strftime(
        "%Y-%m-%dT%H:%M:%S.%f")[:-3] + "Z"


@dataclass
class ProcessRecord:
    parent_pid: int = 0
    pid: int = 0
    pgid: int = 0
    argv: list = field(default_factory=list)
    cwd: str = ""
    env_keys: list = field(default_factory=list)
    start_utc: str = ""
    end_utc: str = ""
    exit_code: object = None
    termination_reason: str = TerminationReason.NONE.value
    log_tail: list = field(default_factory=list)

    def to_dict(self) -> dict:
        return {
            "parentPid": self.parent_pid,
            "pid": self.pid,
            "pgid": self.pgid,
            "argv": list(self.argv),
            "cwd": self.cwd,
            "envKeys": list(self.env_keys),
            "startUtc": self.start_utc,
            "endUtc": self.end_utc,
            "exitCode": self.exit_code,
            "terminationReason": self.termination_reason,
            "logTail": list(self.log_tail),
        }


def read_tail(path, max_bytes: int = 65536, max_lines: int = 200) -> list:
    """Incremental tail of a possibly large log without loading it fully."""
    p = pathlib.Path(path)
    try:
        size = p.stat().st_size
    except OSError:
        return []
    with open(p, "rb") as fh:
        fh.seek(max(0, size - max_bytes))
        data = fh.read()
    text = data.decode("utf-8", errors="replace")
    return text.splitlines()[-max_lines:]


def process_group_members(pgid: int) -> list:
    """Snapshot of process IDs in a process group (diagnostic only)."""
    try:
        proc = subprocess.run(
            ["ps", "-eo", "pid=,pgid="], stdout=subprocess.PIPE,
            stderr=subprocess.DEVNULL, text=True)
    except OSError:
        return []
    members = []
    for line in proc.stdout.splitlines():
        parts = line.split()
        if len(parts) == 2 and parts[1].lstrip("-") == str(pgid):
            try:
                members.append(int(parts[0]))
            except ValueError:
                pass
    return members


class SubprocessSupervisor:
    def __init__(self, term_grace: float = TERM_GRACE_SECONDS):
        self.term_grace = term_grace

    # -- launch -----------------------------------------------------------
    def launch(self, argv, cwd=None, env=None, stdout_path=None) -> tuple:
        """Start argv in a new session. Returns (Popen, ProcessRecord)."""
        argv = [str(a) for a in argv]
        out_fh = open(stdout_path, "ab") if stdout_path else subprocess.DEVNULL
        proc = subprocess.Popen(
            argv,
            cwd=str(cwd) if cwd else None,
            env=dict(env) if env is not None else None,
            stdin=subprocess.DEVNULL,
            stdout=out_fh,
            stderr=subprocess.STDOUT,
            start_new_session=True,
            close_fds=True,
        )
        if stdout_path:
            # keep handle reachable for close; Popen does not own it
            proc._uto_out_fh = out_fh  # noqa: SLF001 - internal bookkeeping
        try:
            pgid = os.getpgid(proc.pid)
        except OSError:
            pgid = -1
        record = ProcessRecord(
            parent_pid=os.getpid(),
            pid=proc.pid,
            pgid=pgid,
            argv=argv,
            cwd=str(cwd) if cwd else "",
            env_keys=sorted((os.environ if env is None else env).keys()),
            start_utc=_utcnow(),
        )
        return proc, record

    # -- monitoring -------------------------------------------------------
    def monitor(self, proc, record: ProcessRecord, log_path,
                wall_timeout: float, silence_timeout: float = 0.0,
                cancel_checker=None) -> ProcessRecord:
        """Poll the child until exit, wall timeout, silence timeout or cancel.

        ``log_path``/stdout file mtimes drive the silence clock; polling is
        bounded (POLL_MIN..POLL_MAX) and never reads the whole log.
        """
        start = time.monotonic()
        deadline = start + wall_timeout
        last_activity = start
        last_sig = self._activity_signature(log_path, record)
        while True:
            code = proc.poll()
            if code is not None:
                self._finish(record, code, TerminationReason.EXITED, log_path,
                             proc)
                return record
            if not pid_alive(proc.pid):
                # The kernel forgot our child without a waitable status.
                self._finish(record, None, TerminationReason.PROCESS_LOST,
                             log_path, proc)
                return record
            now = time.monotonic()
            sig = self._activity_signature(log_path, record)
            if sig != last_sig:
                last_sig = sig
                last_activity = now
            if cancel_checker is not None and cancel_checker():
                self._terminate_owned(proc, record,
                                      TerminationReason.CANCELLED, log_path)
                return record
            if now >= deadline:
                self._terminate_owned(proc, record,
                                      TerminationReason.WALL_TIMEOUT, log_path)
                return record
            if silence_timeout > 0 and now - last_activity >= silence_timeout:
                self._terminate_owned(proc, record,
                                      TerminationReason.SILENCE_TIMEOUT,
                                      log_path)
                return record
            time.sleep(min(POLL_MAX, max(POLL_MIN, (deadline - now) / 4)))

    def _activity_signature(self, log_path, record: ProcessRecord):
        sig = []
        for p in (log_path, getattr(record, "_stdout_path", "")):
            if not p:
                continue
            try:
                st = os.stat(p)
                sig.append((st.st_mtime_ns, st.st_size))
            except OSError:
                sig.append(None)
        return tuple(sig)

    # -- termination ------------------------------------------------------
    @staticmethod
    def _close_stdout(proc) -> None:
        fh = getattr(proc, "_uto_out_fh", None)
        if fh is not None:
            try:
                fh.close()
            except OSError:
                pass
            proc._uto_out_fh = None

    def _finish(self, record: ProcessRecord, code, reason, log_path,
                proc=None) -> None:
        record.end_utc = _utcnow()
        record.exit_code = code
        record.termination_reason = reason.value
        if log_path:
            record.log_tail = read_tail(log_path)
        if proc is not None:
            self._close_stdout(proc)

    @staticmethod
    def _group_alive(pgid: int) -> bool:
        if pgid <= 0:
            return False
        try:
            os.killpg(pgid, 0)
        except ProcessLookupError:
            return False
        except PermissionError:
            return True
        except OSError:
            return False
        return True

    @staticmethod
    def _ppids(pids) -> dict:
        """pid → ppid map (diagnostic ps call; empty on any failure)."""
        if not pids:
            return {}
        try:
            proc = subprocess.run(
                ["ps", "-o", "pid=,ppid=", "-p",
                 ",".join(str(p) for p in pids)],
                stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                text=True)
        except OSError:
            return {}
        out = {}
        for line in proc.stdout.splitlines():
            parts = line.split()
            if len(parts) == 2:
                try:
                    out[int(parts[0])] = int(parts[1])
                except ValueError:
                    pass
        return out

    def _owned_members(self, pgid: int, known: set, leader_pid: int) -> set:
        """Current pgid members provably belonging to our run: processes
        seen at SIGTERM time, plus anything a member (or the leader)
        spawned during the settle window — those inherit the pgid, so a
        post-snapshot child must not defeat escalation. A fully recycled
        pgid yields an empty set and must never be signalled."""
        current = set(process_group_members(pgid))
        if not current:
            return set()
        ours = current & set(known)
        anchors = set(known) | {leader_pid}
        for pid, ppid in self._ppids(current).items():
            if ppid in anchors:
                ours.add(pid)
        return ours

    def _terminate_owned(self, proc, record: ProcessRecord,
                         reason: TerminationReason, log_path) -> None:
        """SIGTERM the owned process group, escalate to SIGKILL, classify.

        proc.wait() reaps only the leader — a grandchild that ignored
        SIGTERM keeps the group alive, so group liveness (killpg 0) is
        what gates the SIGKILL, not the leader's exit status.
        """
        record.log_tail = read_tail(log_path) if log_path else []
        pgid = record.pgid
        try:
            live_pgid = os.getpgid(proc.pid)
        except OSError:
            live_pgid = -1
        leader_running = proc.poll() is None
        if leader_running and pgid > 0 and live_pgid == pgid:
            members = process_group_members(pgid)
            record.log_tail.append(
                f"[orchestrator] terminate reason={reason.value} "
                f"pgid={pgid} members={members}")
            try:
                os.killpg(pgid, signal.SIGTERM)
            except (ProcessLookupError, PermissionError):
                pass
            try:
                record.exit_code = proc.wait(timeout=self.term_grace)
            except subprocess.TimeoutExpired:
                record.exit_code = None
            # Leader exited (or wait timed out): the group may still have
            # SIGTERM-ignoring members — let SIGTERM settle briefly, then
            # escalate on group liveness (not the leader's exit status).
            settle_deadline = time.monotonic() + 1.0
            while (self._group_alive(pgid)
                   and time.monotonic() < settle_deadline):
                time.sleep(0.1)
            if record.exit_code is None:
                record.exit_code = proc.poll()  # leader may have died in
            # the settle window — keep the real code if it did
            if self._group_alive(pgid):
                # Guard against pgid reuse: only SIGKILL if a provably
                # ours process still holds the group — an entirely
                # foreign group must never be signalled. `not members`
                # keeps the kill when the initial ps snapshot failed:
                # we created this pgid, so it is ours to reap.
                owned = self._owned_members(pgid, members, proc.pid)
                if owned or not members:
                    try:
                        os.killpg(pgid, signal.SIGKILL)
                    except (ProcessLookupError, PermissionError):
                        pass
            try:
                if proc.poll() is None:
                    record.exit_code = proc.wait(timeout=10)
            except subprocess.TimeoutExpired:
                record.exit_code = None
        elif leader_running:
            # Child escaped its recorded pgid — still our direct child,
            # terminate it by PID (never by name).
            try:
                os.kill(proc.pid, signal.SIGTERM)
            except (ProcessLookupError, PermissionError):
                pass
            try:
                record.exit_code = proc.wait(timeout=self.term_grace)
            except subprocess.TimeoutExpired:
                try:
                    os.kill(proc.pid, signal.SIGKILL)
                except (ProcessLookupError, PermissionError):
                    pass
                try:
                    record.exit_code = proc.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    record.exit_code = None
        else:
            # Leader already dead on entry — its group may still hold
            # orphaned members; settle then SIGKILL on group liveness.
            # The same ownership guard applies: a pgid recycled inside
            # this window is a foreign group and is never signalled.
            record.exit_code = proc.poll()
            if pgid > 0:
                members = set(process_group_members(pgid))
                settle_deadline = time.monotonic() + 1.0
                while (self._group_alive(pgid)
                       and time.monotonic() < settle_deadline):
                    time.sleep(0.1)
                # Same ownership guard as the live-leader branch: with
                # the leader dead on entry the baseline was taken after
                # the fact, so TERM and KILL both require provably-owned
                # members — a foreign group is never signalled.
                owned = self._owned_members(pgid, members, proc.pid)
                if self._group_alive(pgid) and owned:
                    try:
                        os.killpg(pgid, signal.SIGTERM)
                    except (ProcessLookupError, PermissionError):
                        pass
                    settle_deadline = time.monotonic() + 0.5
                    while (self._group_alive(pgid)
                           and time.monotonic() < settle_deadline):
                        time.sleep(0.05)
                    if self._group_alive(pgid) and self._owned_members(
                            pgid, members, proc.pid):
                        try:
                            os.killpg(pgid, signal.SIGKILL)
                        except (ProcessLookupError, PermissionError):
                            pass
        record.end_utc = _utcnow()
        record.termination_reason = reason.value
        if log_path:
            tail = read_tail(log_path)
            merged = record.log_tail + [
                line for line in tail if line not in record.log_tail]
            record.log_tail = merged[-200:]
        self._close_stdout(proc)
