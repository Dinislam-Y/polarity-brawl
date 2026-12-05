"""Unity binary resolution and command construction rules."""
from __future__ import annotations

import hashlib
import pathlib
import re
from dataclasses import dataclass

UNITY_BINARY_TEMPLATE = (
    "/Applications/Unity/Hub/Editor/{version}/Unity.app/Contents/MacOS/Unity"
)
_PROJECT_VERSION_RE = re.compile(r"m_EditorVersion:\s*(\S+)")
# A version extracted from a *tested* revision is untrusted input — it is
# interpolated into the binary path, so it must look like a real version.
UNITY_VERSION_RE = re.compile(r"\d+\.\d+\.\d+[abf]\d+\Z")
_LOG_VERSION_RE = re.compile(r"(?:Editor version:|^Unity)\s*:?\s*(\d+\.\d+\.\d+[abf]\d+)",
                             re.MULTILINE)

# argv tokens that would turn the run into a build or arbitrary code path.
FORBIDDEN_ARGV = frozenset({
    "-buildtarget", "-buildplayer", "-executemethod", "-exportpackage",
    "-createproject", "-importpackage",
})


class UnityResolutionError(RuntimeError):
    pass


@dataclass(frozen=True)
class UnityBinary:
    path: str
    version: str
    project_version_sha256: str
    packages_lock_sha256: str

    def to_dict(self) -> dict:
        return {
            "path": self.path,
            "version": self.version,
            "projectVersionSha256": self.project_version_sha256,
            "packagesLockSha256": self.packages_lock_sha256,
        }


def sha256_file(path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as fh:
        for chunk in iter(lambda: fh.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def read_project_version(project_path) -> str:
    pv = pathlib.Path(project_path) / "ProjectSettings" / "ProjectVersion.txt"
    try:
        text = pv.read_text(encoding="utf-8", errors="replace")
    except OSError as exc:
        raise UnityResolutionError(f"cannot read {pv}: {exc}")
    m = _PROJECT_VERSION_RE.search(text)
    if not m:
        raise UnityResolutionError(f"no m_EditorVersion in {pv}")
    version = m.group(1)
    if not UNITY_VERSION_RE.match(version):
        raise UnityResolutionError(
            f"suspicious m_EditorVersion {version!r} in {pv} — refusing "
            f"to interpolate it into the Unity binary path")
    return version


class UnityBinaryResolver:
    """Resolve the exact Unity binary declared by the project."""

    def __init__(self, template: str = UNITY_BINARY_TEMPLATE):
        self._template = template

    def resolve(self, project_path, pinned_version: str = "") -> UnityBinary:
        project_path = pathlib.Path(project_path)
        version = pinned_version or read_project_version(project_path)
        binary = self._template.format(version=version)
        if not pathlib.Path(binary).is_file():
            raise UnityResolutionError(
                f"Unity binary not found for version {version}: {binary}")
        pv_hash = sha256_file(
            project_path / "ProjectSettings" / "ProjectVersion.txt")
        lock = project_path / "Packages" / "packages-lock.json"
        lock_hash = sha256_file(lock) if lock.is_file() else ""
        return UnityBinary(path=binary, version=version,
                           project_version_sha256=pv_hash,
                           packages_lock_sha256=lock_hash)

    @staticmethod
    def version_in_log(log_head: str) -> str:
        m = _LOG_VERSION_RE.search(log_head)
        return m.group(1) if m else ""


def assert_no_build_tokens(argv) -> None:
    low = {str(a).lower() for a in argv}
    bad = low & FORBIDDEN_ARGV
    if bad:
        raise UnityResolutionError(
            f"forbidden build/execute tokens in argv: {sorted(bad)}")


def build_test_command(binary_path: str, project_path, platform: str,
                       test_filter: str, results_xml, log_file,
                       graphics: bool) -> list:
    """Build the canonical `-runTests` argv. `-quit` is never added here."""
    argv = [
        str(binary_path),
        "-batchmode",
        "-projectPath", str(project_path),
        "-runTests",
        "-testPlatform", str(platform),
        "-testFilter", str(test_filter),
        "-testResults", str(results_xml),
        "-logFile", str(log_file),
    ]
    if not graphics:
        argv.append("-nographics")
    assert_no_build_tokens(argv)
    return argv


def build_compile_command(binary_path: str, project_path, log_file,
                          graphics: bool) -> list:
    """Compilation-only command; `-quit` is legal here (no -runTests)."""
    argv = [
        str(binary_path),
        "-batchmode",
        "-quit",
        "-projectPath", str(project_path),
        "-logFile", str(log_file),
    ]
    if not graphics:
        argv.append("-nographics")
    assert_no_build_tokens(argv)
    return argv
