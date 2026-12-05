"""Unity log parser matrix (spec §28 items 51-60)."""
import pathlib
import tempfile
import unittest

from tools.unity_test_orchestrator.log_parser import (UnityLogParser,
                                                    normalize_line)


class LogParser(unittest.TestCase):
    def setUp(self):
        self.dir = pathlib.Path(tempfile.mkdtemp(prefix="uto-log-"))
        self.parser = UnityLogParser()

    def _report(self, text, name="u.log"):
        p = self.dir / name
        p.write_text(text)
        return self.parser.parse(p)

    # 51
    def test_compile_error(self):
        r = self._report("Assets/A.cs(1,1): error CS1002: ; expected\n")
        self.assertTrue(r.has_compile_error)

    # 52
    def test_unity_abort(self):
        r = self._report("Aborting batchmode due to failure\n")
        self.assertTrue(r.has_abort)

    def test_scripts_compiler_errors(self):
        r = self._report("Scripts have compiler errors.\n")
        self.assertTrue(r.has_compile_error)

    # 53
    def test_crash_signature(self):
        r = self._report("Crash!!!\n")
        self.assertTrue(r.has_crash)
        r2 = self._report("Received signal SIGSEGV segmentation fault\n")
        self.assertTrue(r2.has_crash)

    # 54
    def test_missing_reference(self):
        r = self._report("MissingReferenceException: destroyed\n")
        self.assertTrue(any(f.category == "missing_reference"
                            for f in r.fingerprints))

    # 55
    def test_job_temp_alloc(self):
        r = self._report("Internal: JobTempAlloc has allocations\n")
        self.assertTrue(any(f.category == "job_temp_alloc"
                            for f in r.fingerprints))

    # 56
    def test_exact_allowlisted_warning(self):
        r = self._report("NullReferenceException: at X.Y()\n")
        fp = r.fingerprints[0].fingerprint
        self.assertEqual(r.unexpected([fp]), [])

    # 57
    def test_unexpected_warning(self):
        r = self._report("NullReferenceException: at X.Y()\n")
        self.assertEqual(len(r.unexpected([])), 1)
        self.assertEqual(len(r.unexpected(["other fingerprint"])), 1)

    # 58
    def test_build_marker(self):
        r = self._report("BuildPipeline.BuildPlayer started\n")
        self.assertTrue(r.has_build_marker)

    def test_bee_backend_not_a_build_marker(self):
        # Real-Unity regression: Resources/BuildPipeline/bee_backend runs on
        # every script compile — must not trip the player-build detector.
        r = self._report(
            "Starting: /Applications/Unity/Hub/Editor/6000.3.22f1/Unity.app/"
            "Contents/Resources/BuildPipeline/bee_backend --ipc "
            "--dagfile=\"Library/Bee/x.dag\" ScriptAssemblies\n"
            "*** Tundra build success (0.20 seconds), 1 items updated\n")
        self.assertFalse(r.has_build_marker)

    def test_build_marker_variants(self):
        for line in ("Switching Build Target to iOS",
                     "Build completed with a result of 'Succeeded'",
                     "Building Player..."):
            r = self._report(line + "\n")
            self.assertTrue(r.has_build_marker, line)

    # 59
    def test_package_mutation(self):
        r = self._report("Packages/manifest.json changed on disk\n")
        self.assertTrue(r.has_package_mutation)

    def test_package_resolve_is_not_mutation(self):
        # Real-Unity regression: cold imports legitimately resolve packages;
        # "Restoring resolved packages state from cache" must not flag.
        r = self._report(
            "[Package Manager] Restoring resolved packages state from cache\n"
            "[Package Manager] Registered 51 packages:\n"
            "[Package Manager] Done registering packages in 0.02 seconds\n")
        self.assertFalse(r.has_package_mutation)

    # 60
    def test_playmode_prep_failure(self):
        for line in ("Too many instant steps performed",
                     "SaveCurrentModifiedScenesIfUserWantsTo was called",
                     "ExitPlayModeTask"):
            r = self._report(line + "\n")
            self.assertTrue(r.has_playmode_prep_failure, line)

    def test_normalization_keeps_semantics(self):
        line = ("2026-09-22T10:00:00Z /Users/x/worktree/Assets/A.cs "
                "pid=123 MissingReferenceException: boom")
        fp = normalize_line(line)
        self.assertIn("MissingReferenceException: boom", fp)
        self.assertNotIn("/Users/x", fp)
        self.assertNotIn("123", fp)
        self.assertNotIn("2026-09-22", fp)

    def test_fingerprint_dedup_counts(self):
        r = self._report("NullReferenceException: a\n"
                         "NullReferenceException: a\n")
        self.assertEqual(len(r.fingerprints), 1)
        self.assertEqual(r.fingerprints[0].count, 2)

    def test_large_log_streaming(self):
        p = self.dir / "big.log"
        with open(p, "w") as fh:
            for i in range(100000):
                fh.write(f"routine line {i}\n")
            fh.write("Crash!!!\n")
        r = self.parser.parse(p)
        self.assertTrue(r.has_crash)
        self.assertEqual(r.lines_scanned, 100001)

    def test_missing_log_is_empty_report(self):
        r = self.parser.parse(self.dir / "none.log")
        self.assertEqual(r.lines_scanned, 0)
        self.assertFalse(r.has_crash)


if __name__ == "__main__":
    unittest.main()
