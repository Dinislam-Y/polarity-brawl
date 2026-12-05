"""Incremental Unity editor log parser with warning fingerprints.

The log is streamed line-by-line (never fully loaded). Each match produces a
``WarningFingerprint`` whose ``fingerprint`` is the message with absolute
paths, PIDs and timestamps normalized away — the semantic text is retained.
Only exact fingerprints may be allowlisted by a plan; there is no broad
ignore.
"""
from __future__ import annotations

import pathlib
import re
from dataclasses import dataclass, field, replace

from .models import WarningFingerprint

# Absolute paths: POSIX and Windows drive-letter forms; path components may
# carry @, +, parens (PackageCache names like `pkg@abc123` must survive as
# one token). A bare space inside a component is still excluded — otherwise
# normalization would swallow trailing semantic text.
_ABS_PATH = re.compile(
    r"(?:[A-Za-z]:[\\/])?(?:[\\/][\w.\-~@()+]+){2,}[\\/]?")
_TS = re.compile(r"\d{4}-\d{2}-\d{2}[T ][0-9:.]+Z?")
_BRACKET_TS = re.compile(r"\[\d{2}:\d{2}:\d{2}(?:\.\d+)?\]")
_PID = re.compile(r"\bpid\s*[=:]?\s*\d+\b", re.IGNORECASE)
_KV_NUM = re.compile(
    r'("(?:processId|pid|time|timestamp|startTime)"\s*:\s*)\d+',
    re.IGNORECASE)

# (category, severity, regex). severity: fatal | warning
PATTERNS = [
    ("compile_error", "fatal", re.compile(r"error CS\d+")),
    ("compile_abort", "fatal",
     re.compile(r"Scripts have compiler errors")),
    ("batchmode_abort", "fatal", re.compile(r"Aborting batchmode")),
    ("crash", "fatal",
     re.compile(r"Crash!!!|segmentation fault", re.IGNORECASE)),
    ("player_build", "fatal",
     re.compile(r"BuildPipeline\.BuildPlayer|\bBuilding Player\b|"
                r"Switching Build Target|build target switched|"
                r"Build completed with a result of",
                re.IGNORECASE)),
    ("missing_reference", "warning",
     re.compile(r"MissingReferenceException")),
    ("null_reference", "warning", re.compile(r"NullReferenceException")),
    ("invalid_operation", "warning",
     re.compile(r"InvalidOperationException")),
    ("job_temp_alloc", "warning", re.compile(r"JobTempAlloc")),
    ("leak", "warning",
     re.compile(r"\bleak(ed|s|ing)?\b", re.IGNORECASE)),
    ("instant_steps", "fatal",
     re.compile(r"Too many instant steps|ExitPlayModeTask|"
                r"SaveCurrentModifiedScenesIfUserWantsTo")),
    ("render_texture", "warning",
     re.compile(r"RenderTexture\.Create failed")),
    ("package_mutation", "fatal",
     re.compile(r"(?:manifest|packages-lock)\.json.*"
                r"(?:changed|rewritten|modified)",
                re.IGNORECASE)),
]


WARNING_CATEGORIES = frozenset(
    c for c, severity, _ in PATTERNS if severity == "warning")


def normalize_line(line: str) -> str:
    """Normalize volatile bits only; keep the semantic message intact."""
    s = line.strip()
    s = _TS.sub("<TS>", s)
    s = _BRACKET_TS.sub("[<TS>]", s)
    s = _KV_NUM.sub(r"\1<N>", s)
    s = _PID.sub("pid=<PID>", s)
    s = _ABS_PATH.sub("<PATH>", s)
    s = re.sub(r"\s+", " ", s)
    return s


@dataclass
class LogReport:
    fingerprints: list = field(default_factory=list)
    has_compile_error: bool = False
    has_crash: bool = False
    has_abort: bool = False
    has_build_marker: bool = False
    has_playmode_prep_failure: bool = False
    has_package_mutation: bool = False
    lines_scanned: int = 0

    def warning_fingerprints(self) -> list:
        """Only warning-severity fingerprints — fatal categories (compile
        errors, crashes, build markers) are handled as gates, not warnings."""
        return [f for f in self.fingerprints
                if f.category in WARNING_CATEGORIES]

    def unexpected(self, allowed) -> list:
        allowed = set(allowed or ())
        return [f for f in self.warning_fingerprints()
                if f.fingerprint not in allowed]

    def to_dict(self) -> dict:
        return {
            "fingerprints": [f.to_dict() for f in self.fingerprints],
            "hasCompileError": self.has_compile_error,
            "hasCrash": self.has_crash,
            "hasAbort": self.has_abort,
            "hasBuildMarker": self.has_build_marker,
            "hasPlaymodePrepFailure": self.has_playmode_prep_failure,
            "hasPackageMutation": self.has_package_mutation,
            "linesScanned": self.lines_scanned,
        }


class UnityLogParser:
    def parse(self, path) -> LogReport:
        report = LogReport()
        seen = {}
        try:
            fh = open(path, "r", encoding="utf-8", errors="replace")
        except OSError:
            return report
        with fh:
            for line in fh:
                report.lines_scanned += 1
                for category, severity, pattern in PATTERNS:
                    if pattern.search(line):
                        fp = normalize_line(line)
                        if fp in seen:
                            idx = seen[fp]
                            old = report.fingerprints[idx]
                            report.fingerprints[idx] = replace(
                                old, count=old.count + 1)
                        else:
                            seen[fp] = len(report.fingerprints)
                            report.fingerprints.append(WarningFingerprint(
                                category=category, fingerprint=fp,
                                count=1, sample=line.strip()[:500]))
                        if severity == "fatal":
                            if category in ("compile_error", "compile_abort"):
                                report.has_compile_error = True
                            elif category == "batchmode_abort":
                                report.has_abort = True
                            elif category == "crash":
                                report.has_crash = True
                            elif category == "player_build":
                                report.has_build_marker = True
                            elif category == "instant_steps":
                                report.has_playmode_prep_failure = True
                            elif category == "package_mutation":
                                report.has_package_mutation = True
                        break  # first matching category owns the line
        return report
