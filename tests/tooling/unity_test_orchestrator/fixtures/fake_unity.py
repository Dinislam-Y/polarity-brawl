#!/usr/bin/env python3
"""Fake Unity executable for orchestrator tests (stdlib only).

Mode is selected by env ``FAKE_UNITY_MODE`` or ``--fake-mode <mode>``.
Recognized argv: ``-testResults <xml>``, ``-logFile <log>``,
``-testPlatform``, ``-testFilter``, ``-projectPath``. Everything else is
ignored, exactly like a tolerant CLI.

Modes: pass | fail | zero | stale | malformed | truncate | compile-error |
warning | crash | hang | silent-hang | spawn-child | no-xml | late-xml |
exit3 | exit-fast | ignore-term | termable
"""
import os
import re
import signal
import subprocess
import sys
import time

XML_PASS = """<?xml version="1.0" encoding="utf-8"?>
<test-run id="0" testcasecount="3" result="Passed" total="3" passed="3" failed="0" skipped="0" inconclusive="0" duration="0.5">
  <test-suite type="Assembly" name="Fake" result="Passed" total="3" passed="3" failed="0" skipped="0" inconclusive="0">
    <test-case fullname="Fake.Tests.A" result="Passed" duration="0.1" seed="1"/>
    <test-case fullname="Fake.Tests.B" result="Passed" duration="0.2" seed="1"/>
    <test-case fullname="Fake.Tests.C" result="Passed" duration="0.2" seed="1"/>
  </test-suite>
</test-run>
"""

XML_FAIL = """<?xml version="1.0" encoding="utf-8"?>
<test-run id="0" testcasecount="2" result="Failed" total="2" passed="1" failed="1" skipped="0" inconclusive="0" duration="0.3">
  <test-suite type="Assembly" name="Fake" result="Failed" total="2" passed="1" failed="1" skipped="0" inconclusive="0">
    <test-case fullname="Fake.Tests.A" result="Passed" duration="0.1" seed="1"/>
    <test-case fullname="Fake.Tests.B" result="Failed" duration="0.2" seed="1">
      <failure><message>expected true</message><stack-trace>at Fake.Tests.B()</stack-trace></failure>
    </test-case>
  </test-suite>
</test-run>
"""

XML_ZERO = """<?xml version="1.0" encoding="utf-8"?>
<test-run id="0" testcasecount="0" result="Passed" total="0" passed="0" failed="0" skipped="0" inconclusive="0" duration="0">
  <test-suite type="Assembly" name="Fake" result="Passed" total="0" passed="0" failed="0" skipped="0" inconclusive="0"/>
</test-run>
"""

XML_MALFORMED = "<test-run total=\"1\"><test-suite><test-case fullname="

XML_TRUNCATED = """<?xml version="1.0"?>
<test-run id="0" testcasecount="1" result="Passed" total="1" passed="1" failed="0" skipped="0" inconclusive="0">
  <test-suite type="Assembly" name="Fake" total="1" passed="1">
    <test-case fullname="Fake.Tests.A" result="Passed" durat"""


def arg(name):
    try:
        return sys.argv[sys.argv.index(name) + 1]
    except (ValueError, IndexError):
        return ""


def _mode_file():
    """Per-worktree mode override: FAKE_UNITY_MODE_<WORKTREE-NAME> env first
    (worktree dir name, uppercased, dashes→underscores), then a
    <worktree>/.fake-unity-mode file next to the project dir."""
    project = arg("-projectPath")
    if not project:
        return ""
    wt_name = os.path.basename(os.path.dirname(os.path.abspath(project)))
    env_key = "FAKE_UNITY_MODE_" + re.sub(r"[^A-Za-z0-9]", "_",
                                          wt_name).upper()
    if os.environ.get(env_key):
        return os.environ[env_key]
    marker = os.path.join(os.path.dirname(os.path.abspath(project)),
                          ".fake-unity-mode")
    try:
        with open(marker, "r", encoding="utf-8") as fh:
            return fh.read().strip()
    except OSError:
        return ""


def _project_version() -> str:
    """Report the tested project's version, like a real Unity header."""
    pv = os.path.join(arg("-projectPath"), "ProjectSettings",
                      "ProjectVersion.txt")
    try:
        with open(pv, "r", encoding="utf-8") as fh:
            m = re.search(r"m_EditorVersion:\s*(\S+)", fh.read())
            if m:
                return m.group(1)
    except OSError:
        pass
    return "6000.3.22f1"


def main() -> int:
    mode = (os.environ.get("FAKE_UNITY_MODE") or arg("--fake-mode")
            or _mode_file() or "pass")
    # Signal behavior must be armed before any I/O — a SIGTERM landing
    # during startup must still hit the mode's intended disposition.
    if mode == "termable":
        signal.signal(signal.SIGTERM, lambda s, f: sys.exit(0))
    elif mode == "ignore-term":
        signal.signal(signal.SIGTERM, signal.SIG_IGN)
    xml_path = arg("-testResults")
    log_path = arg("-logFile")

    def log(text):
        if log_path:
            with open(log_path, "a", encoding="utf-8") as fh:
                fh.write(text + "\n")

    def write_xml(text):
        if xml_path:
            with open(xml_path, "w", encoding="utf-8") as fh:
                fh.write(text)

    log(f"Unity Editor version: {_project_version()} (fake)")
    log(f"[fake-unity] mode={mode} pid={os.getpid()}")

    if mode == "pass":
        write_xml(XML_PASS)
        log("Tests finished")
        return 0
    if mode == "fail":
        write_xml(XML_FAIL)
        return 1
    if mode == "fail-warn":
        write_xml(XML_FAIL)
        log("NullReferenceException: candidate-only warning at X.Y()")
        return 1
    if mode == "flaky":
        counter = os.environ.get("FAKE_UNITY_FLAKE_FILE", "")
        count = 0
        if counter:
            try:
                with open(counter, "r", encoding="utf-8") as fh:
                    count = int(fh.read().strip() or "0")
            except (OSError, ValueError):
                count = 0
            with open(counter, "w", encoding="utf-8") as fh:
                fh.write(str(count + 1))
        if count == 0:
            write_xml(XML_FAIL)
            return 1
        write_xml(XML_PASS)
        return 0
    if mode == "dirty":
        project = arg("-projectPath")
        with open(os.path.join(os.path.dirname(os.path.abspath(project)),
                               "unity-generated.txt"), "w") as fh:
            fh.write("mutated\n")
        write_xml(XML_PASS)
        return 0
    if mode == "zero":
        write_xml(XML_ZERO)
        return 0
    if mode == "stale":
        write_xml(XML_PASS)
        old = time.time() - 3600
        os.utime(xml_path, (old, old))
        return 0
    if mode == "malformed":
        write_xml(XML_MALFORMED)
        return 0
    if mode == "truncate":
        write_xml(XML_TRUNCATED)
        return 0
    if mode == "compile-error":
        log("Assets/Foo.cs(12,34): error CS1002: ; expected")
        log("Scripts have compiler errors")
        return 1
    if mode == "warning":
        write_xml(XML_PASS)
        log("MissingReferenceException: The object of type 'X' has been "
            "destroyed")
        return 0
    if mode == "crash":
        # A real crash dump is routinely followed by an 'Aborting
        # batchmode' line — the crash signature must still outrank it.
        log("Crash!!!")
        log("Aborting batchmode and deleting obsolete commands")
        os.abort()
        return 2
    if mode == "hang":
        while True:
            log("heartbeat")
            time.sleep(0.2)
    if mode == "silent-hang":
        while True:
            time.sleep(0.2)
    if mode == "spawn-child":
        child = subprocess.Popen(["sleep", "300"])
        print(f"child={child.pid}", flush=True)
        with open(log_path or os.devnull, "a") as fh:
            fh.write(f"child={child.pid}\n")
        while True:
            time.sleep(0.2)
    if mode == "spawn-stubborn-child":
        # Grandchild that ignores SIGTERM: the leader exits normally on
        # TERM, the group survives — only the killpg(0)+SIGKILL escalation
        # can reap it.
        child = subprocess.Popen([sys.executable, "-c",
                                  "import signal, time\n"
                                  "signal.signal(signal.SIGTERM,"
                                  " signal.SIG_IGN)\n"
                                  "time.sleep(300)\n"])
        with open(log_path or os.devnull, "a") as fh:
            fh.write(f"child={child.pid}\n")
        while True:
            time.sleep(0.2)
    if mode == "no-xml":
        log("runTests completed without producing results")
        return 0
    if mode == "late-xml":
        time.sleep(2.5)
        write_xml(XML_PASS)
        return 0
    if mode == "exit3":
        write_xml(XML_PASS)
        return 3
    if mode == "exit-fast":
        return 0
    if mode == "ignore-term":
        while True:
            time.sleep(0.2)
    if mode == "termable":
        while True:
            time.sleep(0.2)
    log(f"unknown mode {mode}")
    return 9


if __name__ == "__main__":
    sys.exit(main())
