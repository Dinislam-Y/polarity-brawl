"""Global lock matrix (spec §28 items 11-18)."""
import json
import os
import pathlib
import subprocess
import tempfile
import unittest

from tools.unity_test_orchestrator.locking import (FileLock, LockConflict,
                                                 pid_alive, pid_start_time)


class Locking(unittest.TestCase):
    def setUp(self):
        self.dir = pathlib.Path(tempfile.mkdtemp(prefix="uto-lock-"))
        self.lock_path = self.dir / "run.lock"

    def _lock(self) -> FileLock:
        return FileLock(self.lock_path)

    # 11
    def test_first_owner_acquires(self):
        lock = self._lock()
        content = lock.acquire("run-1", "/repo", "UnityProject")
        self.assertTrue(lock.acquired)
        self.assertTrue(self.lock_path.exists())
        self.assertEqual(content["runId"], "run-1")
        self.assertEqual(content["pid"], os.getpid())

    # 12
    def test_second_owner_rejected(self):
        self._lock().acquire("run-1", "/repo", "UnityProject")
        with self.assertRaises(LockConflict):
            self._lock().acquire("run-2", "/repo", "UnityProject")

    # 13
    def test_owner_releases(self):
        lock = self._lock()
        lock.acquire("run-1", "/repo", "UnityProject")
        self.assertTrue(lock.release())
        self.assertFalse(self.lock_path.exists())

    # 14
    def test_wrong_token_refused(self):
        a = self._lock()
        a.acquire("run-1", "/repo", "UnityProject")
        b = self._lock()
        b.acquired = True
        b.token = "not-the-owner-token"
        with self.assertRaises(LockConflict):
            b.release()
        self.assertTrue(self.lock_path.exists())

    # 15
    def test_stale_dead_pid_recovered(self):
        dead_pid = 2_000_000_000  # implausible live pid
        self.lock_path.write_text(json.dumps({
            "schemaVersion": 1, "runId": "old", "pid": dead_pid,
            "processStart": "", "repo": "/r", "project": "U",
            "createdUtc": "x", "ownerToken": "t"}))
        lock = self._lock()
        self.assertTrue(lock.is_stale())
        receipt = lock.recover_stale(self.dir / "receipts")
        self.assertFalse(self.lock_path.exists())
        self.assertTrue(pathlib.Path(receipt).exists())

    # 16
    def test_live_pid_not_stale(self):
        lock = self._lock()
        lock.acquire("run-1", "/repo", "UnityProject")  # pid = us (alive)
        other = self._lock()
        self.assertFalse(other.is_stale())
        with self.assertRaises(LockConflict):
            other.recover_stale(self.dir)
        lock.release()

    # 17
    def test_pid_reuse_guarded(self):
        # Lock claims our own live PID but a different start time → stale.
        self.lock_path.write_text(json.dumps({
            "schemaVersion": 1, "runId": "old", "pid": os.getpid(),
            "processStart": "Thu Jan  1 00:00:00 1970", "repo": "/r",
            "project": "U", "createdUtc": "x", "ownerToken": "t"}))
        self.assertTrue(self._lock().is_stale())

    # 18
    def test_crash_receipt_preserved(self):
        self.lock_path.write_text(json.dumps({
            "schemaVersion": 1, "runId": "crashed", "pid": 2_000_000_001,
            "processStart": "", "repo": "/r", "project": "U",
            "createdUtc": "x", "ownerToken": "t"}))
        receipt = self._lock().recover_stale(self.dir / "r")
        data = json.loads(pathlib.Path(receipt).read_text())
        self.assertEqual(data["content"]["runId"], "crashed")

    def test_release_without_acquire_is_noop(self):
        self.assertFalse(self._lock().release())

    # QA-1 D3: lock must be global across all worktrees of one repo
    def test_lock_path_shared_across_worktrees(self):
        import helpers
        repo = helpers.make_repo()
        self.addCleanup(__import__("shutil").rmtree, repo, True)
        linked = self.dir / "linked-wt"
        helpers.git(repo, "worktree", "add", "--detach", str(linked),
                    "HEAD")
        self.addCleanup(lambda: helpers.git(
            repo, "worktree", "remove", "--force", str(linked))
            if linked.exists() else None)
        main_path = FileLock.default_path(repo, "UnityProject")
        wt_path = FileLock.default_path(linked, "UnityProject")
        self.assertEqual(main_path, wt_path)
        # and it lives under the shared git dir, never inside a worktree
        self.assertIn(".git", main_path.parts)
        self.assertFalse(str(main_path).startswith(str(linked)))

    # QA-1 D10: a corrupt lock older than the grace window is a crashed
    # writer's residue — recoverable with a receipt, never a lockout
    def test_corrupt_old_lock_recovered(self):
        self.lock_path.write_text("{not json")
        old = os.path.getmtime(self.lock_path) - 60
        os.utime(self.lock_path, (old, old))
        lock = self._lock()
        self.assertTrue(lock.is_stale())
        receipt = lock.recover_stale(self.dir / "receipts")
        self.assertFalse(self.lock_path.exists())
        data = json.loads(pathlib.Path(receipt).read_text())
        self.assertTrue(data["content"]["unreadable"])

    def test_corrupt_fresh_lock_not_stale(self):
        self.lock_path.write_text("{not json")
        self.assertFalse(self._lock().is_stale())

    # QA-3 m2: release must not delete a file that is not provably ours
    def test_release_refuses_replaced_lock(self):
        lock = self._lock()
        lock.acquire("run-1", "/repo", "UnityProject")
        # attacker/another run replaced the lock file entirely
        self.lock_path.write_text(json.dumps(
            {"pid": os.getpid(), "ownerToken": "foreign"}))
        with self.assertRaises(LockConflict):
            lock.release()

    def test_release_cleans_own_corrupt_lock(self):
        lock = self._lock()
        lock.acquire("run-1", "/repo", "UnityProject")
        # our own file got truncated (crash mid-write elsewhere)
        self.lock_path.write_bytes(b"\x00")
        self.assertTrue(lock.release())
        self.assertFalse(self.lock_path.exists())

    # QA-1 D6: recovery must act on the file it validated — a replaced
    # lock is restored, never deleted
    def test_recover_restores_replaced_lock(self):
        lock = self._lock()
        self.lock_path.write_text(json.dumps({
            "pid": 2_000_000_000, "ownerToken": "stale"}))
        orig_stat = self.lock_path.stat()
        # monkeypatch stat→rename interleave is hard to race; emulate the
        # outcome instead: swap file content so is_stale sees the NEW one
        self.lock_path.write_text(json.dumps(
            {"pid": os.getpid(),
             "processStart": pid_start_time(os.getpid()),
             "ownerToken": "live"}))
        with self.assertRaises(LockConflict):
            lock.recover_stale(self.dir)
        # the live lock survived recovery intact
        self.assertTrue(self.lock_path.exists())
        self.assertEqual(json.loads(self.lock_path.read_text())
                         ["ownerToken"], "live")
        self.assertNotEqual(self.lock_path.stat().st_mtime_ns, 0)
        _ = orig_stat

    # QA-1 F8: exercise the actual inode-mismatch/restore branch — swap
    # the file (new inode) between the snapshot and the rename.
    def test_recover_restores_replaced_lock_inode(self):
        import unittest.mock as mock
        lock = self._lock()
        self.lock_path.write_text(json.dumps(
            {"pid": 2_000_000_000, "ownerToken": "stale"}))
        orig_rename = os.rename

        def swap(src, dst):
            # a fresh live lock lands in the snapshot→rename window
            os.unlink(src)
            pathlib.Path(src).write_text(json.dumps(
                {"pid": os.getpid(), "ownerToken": "live",
                 "processStart": pid_start_time(os.getpid())}))
            return orig_rename(src, dst)

        with mock.patch(
                "tools.unity_test_orchestrator.locking.os.rename",
                side_effect=swap):
            with self.assertRaises(LockConflict):
                lock.recover_stale(self.dir)
        # the live lock was restored, not deleted
        data = json.loads(self.lock_path.read_text())
        self.assertEqual(data["ownerToken"], "live")

    # QA-1 m9: a non-numeric pid is crashed/foreign-writer residue
    def test_non_numeric_pid_is_stale(self):
        self.lock_path.write_text(json.dumps(
            {"pid": "not-a-pid", "ownerToken": "x"}))
        self.assertTrue(self._lock().is_stale())

    # QA-3 D7 / QA-1 F4: a FIFO at the lock path must never wedge
    # open(2)/read(2) — refused fast, never deleted.
    def test_fifo_lock_path_no_hang(self):
        os.mkfifo(self.lock_path)
        lock = self._lock()
        with self.assertRaises(LockConflict):
            lock.read()
        self.assertFalse(lock.is_stale())
        with self.assertRaises(LockConflict):
            lock.recover_stale(self.dir)
        self.assertTrue(self.lock_path.exists())

    # QA-3 R3-4 / QA-1 F4: a dangling symlink at the lock path occupies
    # the name forever under O_EXCL — it must be cleared as residue.
    def test_dangling_symlink_lock_cleared(self):
        os.symlink("/nonexistent/uto-target-xyz", self.lock_path)
        lock = self._lock()
        self.assertTrue(lock.is_stale())
        lock.recover_stale(self.dir)
        self.assertFalse(os.path.lexists(self.lock_path))
        # acquire now succeeds where O_EXCL used to conflict forever
        lock.acquire("run-2", "/repo", "UnityProject")
        self.assertTrue(lock.release())

    # A symlink resolving to a real file is foreign — refused, and the
    # target's content is never read into a receipt.
    def test_resolvable_symlink_lock_refused(self):
        real = self.dir / "real.txt"
        real.write_text('{"pid": "x"}')
        os.symlink(str(real), self.lock_path)
        lock = self._lock()
        self.assertTrue(lock.is_stale())
        with self.assertRaises(LockConflict):
            lock.recover_stale(self.dir)
        self.assertTrue(os.path.lexists(self.lock_path))
        self.assertEqual(real.read_text(), '{"pid": "x"}')

    def test_pid_helpers(self):
        self.assertTrue(pid_alive(os.getpid()))
        self.assertFalse(pid_alive(2_000_000_002))
        self.assertTrue(pid_start_time(os.getpid()))
        self.assertIsNone(pid_start_time(2_000_000_003))


if __name__ == "__main__":
    unittest.main()
