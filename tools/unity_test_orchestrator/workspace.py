"""Isolated exact-SHA disposable git worktree management.

Safety contract: disposable targets live only under the orchestrator's own
test root. The main worktree, the repo parent, ``.git`` and foreign paths are
refused. Cleanup archives a dirty inventory before removing anything and only
ever removes paths recorded as owned by this run.
"""
from __future__ import annotations

import json
import pathlib
import re
import subprocess


class WorkspaceError(RuntimeError):
    pass


def _git(repo: pathlib.Path, *args: str, check: bool = True) -> subprocess.CompletedProcess:
    proc = subprocess.run(
        ["git", "-C", str(repo), *args],
        stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    if check and proc.returncode != 0:
        raise WorkspaceError(
            f"git {' '.join(args)} failed ({proc.returncode}): "
            f"{proc.stderr.strip()}")
    return proc


def git_stdout(repo: pathlib.Path, *args: str) -> str:
    return _git(repo, *args).stdout.strip()


def resolve_revision(repo, ref: str) -> str:
    """Resolve a ref/SHA to a full commit SHA."""
    ref = str(ref)
    if not ref or ref.startswith("-"):
        raise WorkspaceError(f"bad revision ref {ref!r}")
    return git_stdout(pathlib.Path(repo), "rev-parse", "--verify",
                      f"{ref}^{{commit}}")


class GitWorkspaceManager:
    def __init__(self, repo, test_root):
        self.repo = pathlib.Path(repo).resolve()
        if not (self.repo / ".git").exists():
            raise WorkspaceError(f"{self.repo} is not a git worktree")
        self.test_root = pathlib.Path(test_root).resolve()
        self._assert_safe_root(self.test_root)
        self._owned: set = set()

    # -- safety -----------------------------------------------------------
    def _assert_safe_root(self, root: pathlib.Path) -> None:
        forbidden = {pathlib.Path("/"), self.repo,
                     self.repo.parent, self.repo / ".git"}
        if root in forbidden:
            raise WorkspaceError(f"refusing disposable root {root}")
        if self.repo in root.parents:
            # A disposable root inside the repository worktree would show
            # up in `git status` of the main checkout — never acceptable.
            raise WorkspaceError(
                f"refusing disposable root inside the repository: {root}")
        lowered = [p.lower() for p in root.parts]
        if ".git" in lowered:
            raise WorkspaceError(f"refusing disposable root {root}")

    _NAME_RE = re.compile(r"[A-Za-z0-9][A-Za-z0-9._-]{0,127}\Z")

    def _owned_target(self, run_id: str, name: str) -> pathlib.Path:
        if not self._NAME_RE.match(run_id or ""):
            raise WorkspaceError(f"bad run id {run_id!r}")
        if not self._NAME_RE.match(name or ""):
            raise WorkspaceError(f"bad workspace name {name!r}")
        return self.test_root / run_id / name

    def is_owned(self, path) -> bool:
        return pathlib.Path(path).resolve() in self._owned

    def mark_owned(self, path) -> None:
        """Register a path as owned by this run (used by `cleanup` after a
        restart — only state-recorded paths should ever be passed)."""
        p = pathlib.Path(path).resolve()
        if self.test_root not in p.parents:
            raise WorkspaceError(f"cannot own path outside test root: {p}")
        self._owned.add(p)

    # -- operations -------------------------------------------------------
    def create_worktree(self, sha: str, run_id: str, name: str) -> pathlib.Path:
        sha = resolve_revision(self.repo, sha)
        target = self._owned_target(run_id, name)
        for wt in self._existing_worktrees():
            if target == wt:
                raise WorkspaceError(
                    f"target {target} collides with existing worktree")
        if target.exists():
            raise WorkspaceError(f"target {target} already exists")
        target.parent.mkdir(parents=True, exist_ok=True)
        _git(self.repo, "worktree", "add", "--detach", str(target), sha)
        try:
            head = git_stdout(target, "rev-parse", "HEAD")
            if head.lower() != sha.lower():
                raise WorkspaceError(
                    f"worktree HEAD {head} != requested {sha}")
        except Exception:
            self._remove_force(target)
            raise
        self._owned.add(target)
        return target

    def _existing_worktrees(self) -> set:
        out = _git(self.repo, "worktree", "list", "--porcelain").stdout
        paths = set()
        for line in out.splitlines():
            if line.startswith("worktree "):
                p = line[len("worktree "):].strip()
                try:
                    paths.add(pathlib.Path(p).resolve())
                except OSError:
                    pass
        return paths

    def status_porcelain(self, worktree) -> str:
        return _git(pathlib.Path(worktree), "status", "--porcelain").stdout

    def diff_text(self, worktree) -> str:
        return _git(pathlib.Path(worktree), "diff", "HEAD").stdout

    def archive_dirty_inventory(self, worktree, archive_dir) -> dict:
        """Capture status + diff of a disposable worktree before cleanup."""
        wt = pathlib.Path(worktree)
        inventory = {
            "worktree": str(wt),
            "statusPorcelain": self.status_porcelain(wt),
            "diffBytes": 0,
        }
        archive_dir = pathlib.Path(archive_dir)
        archive_dir.mkdir(parents=True, exist_ok=True)
        diff = self.diff_text(wt)
        (archive_dir / f"{wt.name}-git-diff.patch").write_text(
            diff, encoding="utf-8")
        inventory["diffBytes"] = len(diff.encode("utf-8"))
        (archive_dir / f"{wt.name}-git-status.txt").write_text(
            inventory["statusPorcelain"], encoding="utf-8")
        return inventory

    def remove_worktree(self, worktree, archive_dir=None) -> dict:
        wt = pathlib.Path(worktree).resolve()
        if wt not in self._owned:
            raise WorkspaceError(f"refusing to remove unowned worktree {wt}")
        if wt == self.test_root or self.test_root not in wt.parents:
            raise WorkspaceError(f"owned path {wt} escapes test root")
        inventory = {"worktree": str(wt), "archived": False}
        if archive_dir is not None and wt.exists():
            inv = self.archive_dirty_inventory(wt, archive_dir)
            inventory.update(inv)
            inventory["archived"] = True
        self._remove_force(wt)
        self._owned.discard(wt)
        return inventory

    def _remove_force(self, wt: pathlib.Path) -> None:
        proc = _git(self.repo, "worktree", "remove", "--force", str(wt),
                    check=False)
        if proc.returncode != 0:
            _git(self.repo, "worktree", "prune")
            if wt.exists():
                raise WorkspaceError(
                    f"cannot remove owned worktree {wt}: "
                    f"{proc.stderr.strip()}")

    def prune(self) -> None:
        _git(self.repo, "worktree", "prune")

    def to_receipt(self) -> dict:
        return {
            "repo": str(self.repo),
            "testRoot": str(self.test_root),
            "owned": sorted(str(p) for p in self._owned),
        }

    def write_receipt(self, path) -> None:
        pathlib.Path(path).write_text(
            json.dumps(self.to_receipt(), indent=2, sort_keys=True) + "\n",
            encoding="utf-8")
