"""NUnit XML matrix (spec §28 items 41-50)."""
import os
import pathlib
import tempfile
import time
import unittest

from tools.unity_test_orchestrator.nunit_parser import (
    InconsistentTotals, MalformedXml, NUnitXmlParser, is_stale)

HEAD = ('<?xml version="1.0"?><test-run id="0" testcasecount="{n}" '
        'result="{res}" total="{n}" passed="{p}" failed="{f}" skipped="{s}" '
        'inconclusive="{i}"><test-suite type="Assembly" name="A" '
        'total="{n}" passed="{p}" failed="{f}" skipped="{s}" '
        'inconclusive="{i}">')
TAIL = "</test-suite></test-run>"


def _xml(cases: str, n=1, res="Passed", p=1, f=0, s=0, i=0) -> str:
    return HEAD.format(n=n, res=res, p=p, f=f, s=s, i=i) + cases + TAIL


def _case(name="T.A", result="Passed", dur="0.1", extra="") -> str:
    return (f'<test-case fullname="{name}" result="{result}" '
            f'duration="{dur}" seed="7"{extra}/>')


class NUnitParser(unittest.TestCase):
    def setUp(self):
        self.dir = pathlib.Path(tempfile.mkdtemp(prefix="uto-xml-"))
        self.parser = NUnitXmlParser()

    def _write(self, text, name="r.xml") -> pathlib.Path:
        p = self.dir / name
        p.write_text(text)
        return p

    # 41
    def test_pass_xml(self):
        r = self.parser.parse(self._write(
            _xml(_case("T.A") + _case("T.B"), n=2, p=2)))
        self.assertEqual(r.total, 2)
        self.assertEqual(len(r.cases), 2)
        self.assertEqual(r.cases[0].fullname, "T.A")

    # 42
    def test_failure_message_parsed(self):
        xml = _xml(
            '<test-case fullname="T.B" result="Failed" duration="0.2">'
            "<failure><message>expected 1 got 2</message>"
            "<stack-trace>at T.B()</stack-trace></failure>"
            "<output>dbg out</output></test-case>",
            n=1, res="Failed", p=0, f=1)
        r = self.parser.parse(self._write(xml))
        self.assertEqual(r.failed, 1)
        self.assertEqual(r.cases[0].failure_message, "expected 1 got 2")
        self.assertEqual(r.cases[0].stack_trace, "at T.B()")
        self.assertEqual(r.cases[0].output, "dbg out")

    # 43
    def test_skipped_counted(self):
        xml = _xml(_case("T.A") +
                   '<test-case fullname="T.B" result="Skipped" '
                   'duration="0" label="Ignored"/>',
                   n=2, p=1, s=1)
        r = self.parser.parse(self._write(xml))
        self.assertEqual(r.skipped, 1)

    # 44
    def test_zero_tests_parsed(self):
        r = self.parser.parse(self._write(_xml("", n=0, p=0)))
        self.assertEqual(r.total, 0)

    # 45
    def test_stale_xml_detected(self):
        p = self._write(_xml(_case()))
        old = time.time() - 3600
        os.utime(p, (old, old))
        self.assertTrue(is_stale(p, time.time() - 60))
        self.assertFalse(is_stale(p, old - 10))

    # 46
    def test_malformed_xml(self):
        with self.assertRaises(MalformedXml):
            self.parser.parse(self._write("<test-run><oops"))

    # 47
    def test_truncated_xml(self):
        full = _xml(_case("T.A") + _case("T.B"), n=2, p=2)
        with self.assertRaises(MalformedXml):
            self.parser.parse(self._write(full[:len(full) // 2]))

    # 48
    def test_duplicate_names_detected(self):
        xml = _xml(_case("T.A") + _case("T.A"), n=2, p=2)
        r = self.parser.parse(self._write(xml))
        self.assertEqual(r.duplicates, ["T.A"])

    # 49
    def test_inconsistent_totals(self):
        xml = _xml(_case("T.A"), n=5, p=5)
        with self.assertRaises(InconsistentTotals):
            self.parser.parse(self._write(xml))

    # 50
    def test_duration_seed_output_preserved(self):
        xml = _xml('<test-case fullname="T.A" result="Passed" '
                   'duration="1.234" seed="42">'
                   '<output>hello</output>'
                   '<properties><property name="k" value="v"/></properties>'
                   "</test-case>")
        r = self.parser.parse(self._write(xml))
        c = r.cases[0]
        self.assertEqual(c.seed, 42)
        self.assertAlmostEqual(c.duration, 1.234)
        self.assertEqual(c.output, "hello")
        self.assertEqual(c.properties["k"], "v")

    def test_large_xml_streaming(self):
        parts = [_case(f"T.Case{i}") for i in range(20000)]
        xml = _xml("".join(parts), n=20000, p=20000)
        r = self.parser.parse(self._write(xml, "big.xml"))
        self.assertEqual(len(r.cases), 20000)

    def test_missing_file(self):
        with self.assertRaises((MalformedXml, OSError)):
            self.parser.parse(self.dir / "none.xml")

    # QA-2 retest: root result cross-check must be symmetric — a Failed
    # or Error root with zero Failed cases, and a Passed root hiding
    # Failed cases, are both contradictions.
    def test_root_error_result_without_failures_rejected(self):
        xml = _xml(_case("T.A"), n=1, res="Error", p=1, f=0)
        with self.assertRaises(InconsistentTotals):
            self.parser.parse(self._write(xml))

    def test_root_passed_result_with_failed_case_rejected(self):
        xml = _xml(_case("T.A", result="Failed"), n=1, res="Passed",
                   p=0, f=1)
        with self.assertRaises(InconsistentTotals):
            self.parser.parse(self._write(xml))

    def test_root_failed_result_consistent(self):
        xml = _xml(_case("T.A", result="Failed"), n=1, res="Failed",
                   p=0, f=1)
        r = self.parser.parse(self._write(xml))
        self.assertEqual(r.failed, 1)

    # QA-2 retest: only recognized terminal root results are accepted —
    # an exotic label must not launder the case recount.
    def test_root_unknown_result_rejected(self):
        xml = _xml(_case("T.A"), n=1, res="Cancelled", p=1, f=0)
        with self.assertRaises(InconsistentTotals):
            self.parser.parse(self._write(xml))

    def test_root_skipped_result_with_failed_case_rejected(self):
        xml = _xml(_case("T.A", result="Failed"), n=1, res="Skipped",
                   p=0, f=1)
        with self.assertRaises(InconsistentTotals):
            self.parser.parse(self._write(xml))


if __name__ == "__main__":
    unittest.main()
