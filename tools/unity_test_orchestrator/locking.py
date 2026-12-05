"""Global atomic process lock per repo realpath + Unity project.

One Unity test run at a time per repo+project. The lock file is created with
``O_EXCL``; staleness is proven by PID liveness *and* process start time so a
recycled PID is never trusted. Stale recovery writes a receipt instead of
silently deleting, and release requires the owner token.
"""
from __future__ import annotations

import datetime
import json
import os
import pathlib
import stat as stat_mod
import subprocess
import time


class LockConflict(RuntimeError):
    pass


# An unreadable/partially-written lock is only treated as stale after
# this age — a live holder writes complete JSON at acquire, so a corrupt
# file older than the grace window is a crashed writer's residue.
CORRUPT_LOCK_GRACE_SECONDS = 10.0


def _utcnow() -> str:
    return datetime.datetime.now(datetime.timezone.utc).strftime(
        "%Y-%m-%dT%H:%M:%S.%f")[:-3] + "Z"


def pid_start_time(pid: int):
    """Process start timestamp string, or None if the pid is dead."""
    try:
        proc = subprocess.run(
            ["ps", "-o", "lstart=", "-p", str(pid)],
            stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True)
    except OSError:
        return None
    if proc.returncode != 0:
        return None
    out = proc.stdout.strip()
    return out or None


def pid_alive(pid: int) -> bool:
    if pid <= 0:
        return False
    try:
        os.kill(pid, 0)
    except ProcessLookupError:
        return False
    except PermissionError:
        return True
    except OSError:
        return False
    return True


class FileLock:
    SCHEMA = 1

    def __init__(self, lock_path):
        self.path = pathlib.Path(lock_path)
        self.token = ""
        self.acquired = False
        self._inode = None

    @staticmethod
    def _common_dir(repo) -> pathlib.Path:
        repo = pathlib.Path(repo).resolve()
        try:
            out = subprocess.run(
                ["git", "-C", str(repo), "rev-parse", "--git-common-dir"],
                stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                text=True, check=True).stdout.strip()
        except (subprocess.CalledProcessError, OSError) as exc:
            raise LockConflict(
                f"cannot resolve git common dir for {repo}: {exc}")
        common = pathlib.Path(out)
        if not common.is_absolute():
            common = repo / common
        return common.resolve()  # symlinked git dirs share one lock

    @staticmethod
    def lock_dir(repo) -> pathlib.Path:
        """The repository's shared ``uto-locks`` directory."""
        return FileLock._common_dir(repo) / "uto-locks"

    @staticmethod
    def default_path(repo, project) -> pathlib.Path:
        """One lock location per repository, shared by every worktree.

        ``git rev-parse --git-common-dir`` resolves to the main ``.git``
        directory for both the primary checkout and linked worktrees, so
        the lock is genuinely repo-global and never appears in a
        worktree's ``git status``.
        """
        import hashlib
        common = FileLock._common_dir(repo)
        digest = hashlib.sha256(
            f"{common}/{project}".encode("utf-8")).hexdigest()[:16]
        return common / "uto-locks" / f"{digest}.lock"

    def acquire(self, run_id: str, repo, project) -> dict:
        self.path.parent.mkdir(parents=True, exist_ok=True)
        self.token = os.urandom(16).hex()
        content = {
            "schemaVersion": self.SCHEMA,
            "runId": run_id,
            "pid": os.getpid(),
            "processStart": pid_start_time(os.getpid()) or "",
            "repo": str(pathlib.Path(repo).resolve()),
            "project": str(project),
            "createdUtc": _utcnow(),
            "ownerToken": self.token,
        }
        payload = json.dumps(content, indent=2, sort_keys=True).encode("utf-8")
        try:
            fd = os.open(self.path, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o644)
        except FileExistsError:
            raise LockConflict(f"lock exists: {self.path}")
        try:
            with os.fdopen(fd, "wb") as fh:
                self._inode = os.fstat(fh.fileno()).st_ino
                fh.write(payload)
                fh.flush()
                os.fsync(fh.fileno())
        except BaseException:
            self.path.unlink(missing_ok=True)
            raise
        self.acquired = True
        return content

    def read(self) -> dict:
        # O_NONBLOCK + fstat before read: a FIFO/device at the lock path
        # must never wedge the caller on open(2) or read(2).
        try:
            fd = os.open(self.path, os.O_RDONLY | os.O_NONBLOCK)
        except OSError as exc:
            raise LockConflict(f"cannot read lock {self.path}: {exc}")
        try:
            with os.fdopen(fd, "rb") as fh:
                fd = -1
                st = os.fstat(fh.fileno())
                if not stat_mod.S_ISREG(st.st_mode):
                    raise LockConflict(
                        f"lock {self.path} is not a regular file")
                raw = fh.read(1 << 20)
        except LockConflict:
            raise
        except OSError as exc:
            raise LockConflict(f"cannot read lock {self.path}: {exc}")
        try:
            return json.loads(raw.decode("utf-8", errors="replace"))
        except ValueError as exc:
            raise LockConflict(f"cannot parse lock {self.path}: {exc}")

    def describe_holder(self) -> dict:
        try:
            data = self.read()
        except LockConflict:
            return {"exists": self.path.exists(), "readable": False}
        data = dict(data)
        data.pop("ownerToken", None)
        data["exists"] = True
        data["readable"] = True
        try:
            pid = int(data.get("pid") or -1)
        except (TypeError, ValueError):
            pid = -1
        data["alive"] = pid_alive(pid)
        return data

    def _stale_check(self, data, st) -> bool:
        """Staleness on a captured snapshot: recorded PID provably gone or
        reused, or an unreadable lock older than the corrupt grace."""
        if not stat_mod.S_ISREG(st.st_mode):
            # A directory/FIFO at the lock path is foreign — never treat
            # it as a removable stale lock.
            return False
        if data is None:
            return (time.time() - st.st_mtime) > CORRUPT_LOCK_GRACE_SECONDS
        try:
            pid = int(data.get("pid") or -1)
        except (TypeError, ValueError):
            return True  # malformed pid — crashed/foreign writer
        if not pid_alive(pid):
            return True
        recorded = data.get("processStart") or ""
        current = pid_start_time(pid)
        if recorded and current and recorded != current:
            return True  # PID reused by another process
        return False

    def is_stale(self) -> bool:
        try:
            data = self.read()
        except LockConflict:
            data = None
        try:
            st = self.path.stat()
        except OSError:
            return True  # gone, dangling link, or unreadable entry
        return self._stale_check(data, st)

    def recover_stale(self, receipt_dir=None) -> pathlib.Path:
        """Atomically remove a proven-stale lock, preserving a receipt.

        Content and identity are captured on ONE fd (open+fstat+read), so
        a path swap between the two can never pair stale content with a
        live inode. The file is then renamed aside and its inode compared
        against that snapshot; if the path was replaced in between
        (another run acquired a fresh lock), the newer file is restored
        and the recovery aborts — a live lock is never deleted.
        """
        try:
            lst = os.lstat(self.path)
        except OSError:
            lst = None
        if lst is not None and stat_mod.S_ISLNK(lst.st_mode):
            # A symlink is never a lock we created. A dangling one only
            # occupies the path — clear it; a resolvable one points at a
            # foreign file whose contents must not leak into a receipt.
            try:
                self.path.stat()
            except OSError:
                return self._rename_dangling()
            raise LockConflict(
                f"lock {self.path} is a symlink — refusing")
        try:
            fd = os.open(self.path, os.O_RDONLY | os.O_NONBLOCK)
        except OSError:
            fd = None
        if fd is None:
            data, st = None, None
            try:
                st = self.path.stat()
            except OSError:
                return self._rename_dangling()
        else:
            with os.fdopen(fd, "rb") as fh:
                st = os.fstat(fh.fileno())
                if not stat_mod.S_ISREG(st.st_mode):
                    raise LockConflict(
                        f"lock {self.path} is not a regular file — "
                        f"refusing")
                try:
                    raw = fh.read(1 << 20)
                    data = json.loads(raw.decode("utf-8",
                                                 errors="replace"))
                except (OSError, ValueError):
                    data = None
        if not self._stale_check(data, st):
            raise LockConflict(
                f"lock {self.path} is held by a live process")
        tmp = self.path.with_name(
            f"{self.path.name}.recover-{os.urandom(6).hex()}")
        try:
            os.rename(self.path, tmp)
        except FileNotFoundError:
            return self.path  # vanished between stat and rename
        if os.stat(tmp).st_ino != st.st_ino:
            # Path was replaced between the staleness check and the
            # rename — tmp holds someone else's newer lock; put it back.
            if not self.path.exists():
                os.rename(tmp, self.path)
                tmp = self.path
            raise LockConflict(
                f"lock {self.path} changed during recovery; "
                f"displaced file preserved at {tmp}")
        receipt = None
        if receipt_dir is not None:
            receipt_dir = pathlib.Path(receipt_dir)
            receipt_dir.mkdir(parents=True, exist_ok=True)
            stamp = _utcnow().replace(":", "-")
            receipt = receipt_dir / f"stale-lock-{stamp}.json"
            if data is not None:
                content = data
            else:
                # Cap the embedded raw content — a garbage file must not
                # produce a garbage-sized receipt; an unreadable one must
                # not abort recovery with an uncaught OSError.
                try:
                    raw = tmp.read_text(encoding="utf-8",
                                        errors="replace")[:65536]
                except OSError:
                    raw = ""
                content = {"unreadable": True, "raw": raw}
            receipt.write_text(json.dumps(
                {"recoveredLock": str(self.path), "content": content,
                 "recoveredUtc": _utcnow()},
                indent=2, sort_keys=True) + "\n", encoding="utf-8")
        tmp.unlink(missing_ok=True)
        return receipt or self.path

    def _rename_dangling(self) -> pathlib.Path:
        """Rename a dangling symlink at the lock path aside.

        ``open``/``stat`` follow links, so a dangling symlink raises
        FileNotFoundError yet still occupies the path — ``O_EXCL``
        acquire would then conflict forever. A symlink is never a lock
        we created, so moving it aside preserves it as residue while
        unblocking acquisition. A real file that raced in is left alone.
        """
        try:
            lst = os.lstat(self.path)
        except OSError:
            return self.path  # genuinely gone
        if not stat_mod.S_ISLNK(lst.st_mode):
            return self.path  # real entry raced in — leave it alone
        tmp = self.path.with_name(
            f"{self.path.name}.dangling-{os.urandom(6).hex()}")
        try:
            os.rename(self.path, tmp)
        except OSError as exc:
            raise LockConflict(
                f"cannot clear dangling lock {self.path}: {exc}")
        try:
            moved = os.lstat(tmp).st_ino
        except OSError:
            moved = -1
        if moved != lst.st_ino:
            # The path was swapped between lstat and rename — tmp holds
            # someone else's real lock; put it back.
            if not os.path.lexists(self.path):
                os.rename(tmp, self.path)
                tmp = self.path
            raise LockConflict(
                f"lock {self.path} changed during dangling-link "
                f"recovery; displaced file preserved at {tmp}")
        return tmp

    def release(self) -> bool:
        """Release only when the caller presents the matching owner token.

        If the file is unreadable we still refuse to delete anything that
        is not provably the file we created — verified by inode."""
        if not self.acquired:
            return False
        try:
            data = self.read()
        except LockConflict:
            try:
                st = self.path.stat()
            except FileNotFoundError:
                self.acquired = False
                return True
            except OSError as exc:
                raise LockConflict(
                    f"cannot verify {self.path} for release: {exc}")
            if self._inode is not None and st.st_ino == self._inode:
                try:
                    self.path.unlink(missing_ok=True)
                except OSError as exc:
                    raise LockConflict(
                        f"cannot release {self.path}: {exc}")
                self.acquired = False
                return True
            raise LockConflict(
                f"refusing to release {self.path}: file was replaced")
        if data.get("ownerToken") != self.token:
            raise LockConflict(
                f"refusing to release {self.path}: token mismatch")
        try:
            self.path.unlink(missing_ok=True)
        except OSError as exc:
            raise LockConflict(f"cannot release {self.path}: {exc}")
        self.acquired = False
        return True

    def __enter__(self):
        return self

    def __exit__(self, *exc):
        if self.acquired:
            try:
                self.release()
            except LockConflict:
                pass
        return False
