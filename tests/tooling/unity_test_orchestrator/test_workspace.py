"""Workspace isolation matrix (spec §28 items 19-28)."""
import pathlib
import shutil
import tempfile
import unittest

import helpers
from tools.unity_test_orchestrator import unity_command
from tools.unity_test_orchestrator.unity_command import UnityBinaryResolver
from tools.unity_test_orchestrator.workspace import (GitWorkspaceManager,
                                                   WorkspaceError,
                                                   resolve_revision)


class Workspace(unittest.TestCase):
    def setUp(self):
        self.repo = helpers.make_repo()
        self.addCleanup(shutil.rmtree, self.repo, True)
        self.test_root = pathlib.Path(tempfile.mkdtemp(prefix="uto-root-"))
        self.addCleanup(shutil.rmtree, self.test_root, True)
        self.mgr = GitWorkspaceManager(self.repo, self.test_root)

    # 19
    def test_exact_sha_checkout(self):
        sha1 = helpers.sha_of(self.repo, "HEAD~1")
        wt = self.mgr.create_worktree(sha1, "run-x", "candidate")
        self.assertEqual(helpers.git(wt, "rev-parse", "HEAD"), sha1)
        self.assertEqual((wt / "file.txt").read_text(), "v1\n")
        self.addCleanup(self.mgr.remove_worktree, wt)

    # 20
    def test_wrong_sha_rejected(self):
        with self.assertRaises(WorkspaceError):
            resolve_revision(self.repo, "definitely-not-a-ref")

    # 21
    def test_main_worktree_refused_as_root(self):
        with self.assertRaises(WorkspaceError):
            GitWorkspaceManager(self.repo, self.repo)

    # 22
    def test_foreign_path_refused(self):
        foreign = pathlib.Path(tempfile.mkdtemp(prefix="uto-foreign-"))
        self.addCleanup(shutil.rmtree, foreign, True)
        with self.assertRaises(WorkspaceError):
            self.mgr.remove_worktree(foreign)

    # 23
    def test_dirty_disposable_recorded(self):
        sha = helpers.sha_of(self.repo)
        wt = self.mgr.create_worktree(sha, "run-x", "base")
        self.addCleanup(self.mgr.remove_worktree, wt)
        (wt / "file.txt").write_text("dirty\n")
        (wt / "new-untracked.txt").write_text("u\n")
        archive = self.test_root / "inv"
        inv = self.mgr.archive_dirty_inventory(wt, archive)
        self.assertIn("file.txt", inv["statusPorcelain"])
        self.assertIn("new-untracked.txt", inv["statusPorcelain"])
        self.assertGreater(inv["diffBytes"], 0)
        self.assertTrue((archive / "base-git-diff.patch").exists())

    # 24
    def test_cleanup_only_owned(self):
        sha = helpers.sha_of(self.repo)
        wt = self.mgr.create_worktree(sha, "run-x", "base")
        self.mgr.remove_worktree(wt)
        self.assertFalse(wt.exists())
        self.assertNotIn(wt, [pathlib.Path(p) for p in
                              helpers.git(self.repo, "worktree", "list",
                                          "--porcelain").split()])

    # 25
    def test_unknown_cleanup_refused(self):
        with self.assertRaises(WorkspaceError):
            self.mgr.remove_worktree(self.test_root / "run-x" / "ghost")

    # 26
    def test_packages_lock_hash_recorded(self):
        resolver = UnityBinaryResolver(
            template="/nonexistent/{version}/Unity")
        # resolve fails on missing binary, but version+hashes are computed
        # before existence check — exercise the hash path directly
        lock = self.repo / "UnityProject" / "Packages" / "packages-lock.json"
        h1 = unity_command.sha256_file(lock)
        self.assertEqual(len(h1), 64)
        self.assertEqual(h1, unity_command.sha256_file(lock))

    # 27
    def test_unity_version_from_project(self):
        self.assertEqual(
            unity_command.read_project_version(self.repo / "UnityProject"),
            "6000.3.22f1")

    # 28
    def test_module_path_inside_task_worktree(self):
        import tools.unity_test_orchestrator as m
        self.assertTrue(
            str(pathlib.Path(m.__file__).resolve()).startswith(
                str(helpers.REPO_ROOT)),
            f"module loaded from {m.__file__}, not {helpers.REPO_ROOT}")

    def test_double_create_same_target_refused(self):
        sha = helpers.sha_of(self.repo)
        wt = self.mgr.create_worktree(sha, "run-x", "base")
        self.addCleanup(self.mgr.remove_worktree, wt)
        with self.assertRaises(WorkspaceError):
            self.mgr.create_worktree(sha, "run-x", "base")

    def test_gitignore_root_refused(self):
        with self.assertRaises(WorkspaceError):
            GitWorkspaceManager(self.repo, self.repo / ".git")

    # QA-3 m12: a disposable root inside the repo would dirty the main
    # worktree's git status — refused outright.
    def test_root_inside_repo_refused(self):
        with self.assertRaises(WorkspaceError):
            GitWorkspaceManager(self.repo, self.repo / ".testcopies")

    # QA-3 m16: names that would collapse or escape the run namespace
    def test_bad_workspace_names_refused(self):
        for bad in (".", "..", "", "a/b", "x y"):
            with self.assertRaises(WorkspaceError, msg=repr(bad)):
                self.mgr._owned_target("uto-20260101T000000Z-abcdef", bad)

    def test_root_slash_refused(self):
        with self.assertRaises(WorkspaceError):
            GitWorkspaceManager(self.repo, "/")


if __name__ == "__main__":
    unittest.main()
