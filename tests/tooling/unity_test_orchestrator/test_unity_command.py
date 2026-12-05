"""Unity command construction matrix (spec §28 items 89-90 + extras)."""
import pathlib
import shutil
import tempfile
import unittest

import helpers
from tools.unity_test_orchestrator.unity_command import (
    FORBIDDEN_ARGV, UnityBinaryResolver, UnityResolutionError,
    assert_no_build_tokens, build_compile_command, build_test_command,
    read_project_version)


class CommandBuild(unittest.TestCase):
    def setUp(self):
        self.repo = helpers.make_repo()
        self.addCleanup(shutil.rmtree, self.repo, True)
        self.project = self.repo / "UnityProject"

    # 89
    def test_batchmode_nographics_default(self):
        argv = build_test_command("/U/Unity", self.project, "EditMode",
                                  "A.B.C", "/out/r.xml", "/out/u.log",
                                  graphics=False)
        self.assertIn("-batchmode", argv)
        self.assertIn("-nographics", argv)
        self.assertIn("-runTests", argv)
        self.assertIn("-testPlatform", argv)
        self.assertNotIn("-quit", argv)

    # 90
    def test_graphics_mode_preserved(self):
        argv = build_test_command("/U/Unity", self.project, "PlayMode",
                                  "A.B", "/r.xml", "/u.log", graphics=True)
        self.assertNotIn("-nographics", argv)

    def test_compile_command_has_quit(self):
        argv = build_compile_command("/U/Unity", self.project, "/c.log",
                                     graphics=False)
        self.assertIn("-quit", argv)
        self.assertNotIn("-runTests", argv)

    def test_forbidden_argv_rejected(self):
        for tok in FORBIDDEN_ARGV:
            with self.assertRaises(UnityResolutionError, msg=tok):
                assert_no_build_tokens(["unity", tok])

    def test_forbidden_case_insensitive(self):
        with self.assertRaises(UnityResolutionError):
            assert_no_build_tokens(["unity", "-BuildTarget"])

    def test_clean_argv_ok(self):
        assert_no_build_tokens(["unity", "-batchmode", "-runTests"])

    def test_version_from_project(self):
        self.assertEqual(read_project_version(self.project), "6000.3.22f1")

    def test_missing_project_version(self):
        with self.assertRaises(UnityResolutionError):
            read_project_version(self.repo / "nope")

    # QA-3 M9: a tested revision's ProjectVersion.txt is untrusted — a
    # traversal payload must never reach the binary path template.
    def test_project_version_traversal_rejected(self):
        pv = self.project / "ProjectSettings" / "ProjectVersion.txt"
        pv.write_text("m_EditorVersion: ../../../../tmp/evil\n")
        with self.assertRaises(UnityResolutionError):
            read_project_version(self.project)

    def test_project_version_malformed_rejected(self):
        pv = self.project / "ProjectSettings" / "ProjectVersion.txt"
        pv.write_text("m_EditorVersion: latest\n")
        with self.assertRaises(UnityResolutionError):
            read_project_version(self.project)

    def test_resolver_missing_binary(self):
        resolver = UnityBinaryResolver(template="/nope/{version}/Unity")
        with self.assertRaises(UnityResolutionError):
            resolver.resolve(self.project)

    def test_resolver_success(self):
        root = pathlib.Path(tempfile.mkdtemp())
        vdir = root / "6000.3.22f1"
        vdir.mkdir()
        fake = vdir / "Unity"
        fake.write_text("#!/bin/sh\n")
        resolver = UnityBinaryResolver(template=str(root) + "/{version}/Unity")
        b = resolver.resolve(self.project, pinned_version="6000.3.22f1")
        self.assertEqual(b.path, str(fake))
        self.assertEqual(b.version, "6000.3.22f1")
        self.assertEqual(len(b.project_version_sha256), 64)
        self.assertEqual(len(b.packages_lock_sha256), 64)

    def test_version_in_log(self):
        v = UnityBinaryResolver.version_in_log(
            "Unity Editor version: 6000.3.22f1 (abc)\nmore")
        self.assertEqual(v, "6000.3.22f1")

    def test_command_has_test_results_and_logfile(self):
        argv = build_test_command("/U", self.project, "EditMode", "F",
                                  "/out/r.xml", "/out/u.log", False)
        self.assertIn("-testResults", argv)
        self.assertIn("/out/r.xml", argv)
        self.assertIn("-logFile", argv)


if __name__ == "__main__":
    unittest.main()
