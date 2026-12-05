"""Shared test helpers: temp git repos, fixture XML, fake unity path."""
import json
import os
import pathlib
import stat
import subprocess
import sys
import tempfile

FIXTURES = pathlib.Path(__file__).parent / "fixtures"
FAKE_UNITY = FIXTURES / "fake_unity.py"
REPO_ROOT = pathlib.Path(__file__).resolve().parents[3]


def fake_unity_executable() -> str:
    """Ensure the fake Unity script is executable and return its path."""
    mode = os.stat(FAKE_UNITY).st_mode
    os.chmod(FAKE_UNITY, mode | stat.S_IXUSR | stat.S_IXGRP | stat.S_IXOTH)
    return str(FAKE_UNITY)


def git(repo, *args) -> str:
    proc = subprocess.run(["git", "-C", str(repo), *args],
                          stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                          text=True)
    assert proc.returncode == 0, f"git {args}: {proc.stderr}"
    return proc.stdout.strip()


def make_repo(with_unity_project: bool = True) -> pathlib.Path:
    """Create a temp git repo with two commits; return repo path."""
    repo = pathlib.Path(tempfile.mkdtemp(prefix="uto-repo-"))
    git(repo, "init", "-q")
    git(repo, "config", "user.email", "uto@test")
    git(repo, "config", "user.name", "uto")
    git(repo, "config", "commit.gpgsign", "false")
    (repo / "file.txt").write_text("v1\n")
    if with_unity_project:
        pv = repo / "UnityProject" / "ProjectSettings"
        pv.mkdir(parents=True)
        (pv / "ProjectVersion.txt").write_text(
            "m_EditorVersion: 6000.3.22f1\n")
        lock = repo / "UnityProject" / "Packages"
        lock.mkdir(parents=True)
        (lock / "packages-lock.json").write_text('{"dependencies": {}}\n')
    git(repo, "add", "-A")
    git(repo, "commit", "-qm", "first")
    (repo / "file.txt").write_text("v2\n")
    git(repo, "add", "-A")
    git(repo, "commit", "-qm", "second")
    return repo


def sha_of(repo, ref="HEAD") -> str:
    return git(repo, "rev-parse", ref)


def write_plan(path, **suite_over) -> pathlib.Path:
    """Write a minimal valid plan; returns path."""
    import json
    suite = {
        "id": "s1",
        "platform": "EditMode",
        "filter": "Fake.Tests",
        "graphics": False,
        "timeoutSeconds": 30,
        "silenceTimeoutSeconds": 10,
        "minimumTestCount": 1,
        "required": True,
        "processIsolation": "suite",
    }
    suite.update(suite_over)
    plan = {"schemaVersion": 1, "project": "UnityProject",
            "unity": {"versionFromProject": True}, "suites": [suite]}
    path = pathlib.Path(path)
    path.write_text(json.dumps(plan))
    return path


def python_env(extra=None) -> dict:
    env = dict(os.environ)
    env.update(extra or {})
    return env
