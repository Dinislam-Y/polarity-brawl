"""Streaming NUnit XML result parser.

Uses ``xml.etree.ElementTree.iterparse`` so multi-hundred-MB result files are
never fully materialized in memory. Raw XML is never rewritten.
"""
from __future__ import annotations

import math
import os
import pathlib
import xml.etree.ElementTree as ET
from dataclasses import dataclass, field

from .models import TestCaseResult


class MalformedXml(RuntimeError):
    pass


class InconsistentTotals(RuntimeError):
    pass


@dataclass
class NUnitResults:
    total: int = 0
    passed: int = 0
    failed: int = 0
    skipped: int = 0
    inconclusive: int = 0
    root_attrs: dict = field(default_factory=dict)
    cases: list = field(default_factory=list)
    duplicates: list = field(default_factory=list)

    def to_dict(self) -> dict:
        return {
            "total": self.total,
            "passed": self.passed,
            "failed": self.failed,
            "skipped": self.skipped,
            "inconclusive": self.inconclusive,
            "rootAttrs": dict(self.root_attrs),
            "duplicates": list(self.duplicates),
            "cases": [c.to_dict() for c in self.cases],
        }


def _int_attr(attrs: dict, *names: str) -> int:
    for n in names:
        v = attrs.get(n)
        if v is not None:
            try:
                return int(v)
            except (TypeError, ValueError):
                continue
    return 0


def _case_from_element(el) -> TestCaseResult:
    a = el.attrib
    case = TestCaseResult(
        fullname=a.get("fullname") or a.get("name") or "",
        result=a.get("result", ""),
        label=a.get("label", ""),
        site=a.get("site", ""),
        seed=_int_attr(a, "seed"),
    )
    try:
        duration = float(a.get("duration") or 0.0)
        # nan/inf would emit invalid literals into strict-JSON evidence
        case.duration = duration if math.isfinite(duration) else 0.0
    except ValueError:
        case.duration = 0.0
    failure = el.find("failure")
    if failure is not None:
        msg = failure.find("message")
        stack = failure.find("stack-trace")
        if msg is not None and msg.text:
            case.failure_message = msg.text
        if stack is not None and stack.text:
            case.stack_trace = stack.text
    out = el.find("output")
    if out is not None and out.text:
        case.output = out.text
    props = el.find("properties")
    if props is not None:
        for p in props.findall("property"):
            case.properties[p.get("name", "")] = p.get("value", "")
    return case


class NUnitXmlParser:
    TERMINAL_RESULTS = {"Passed", "Failed", "Skipped", "Inconclusive"}

    def parse(self, path) -> NUnitResults:
        path = pathlib.Path(path)
        results = NUnitResults()
        seen_root = False
        try:
            context = ET.iterparse(str(path), events=("start", "end"))
            for event, el in context:
                if event == "start" and el.tag == "test-run":
                    results.root_attrs = dict(el.attrib)
                    results.total = _int_attr(el.attrib, "total", "testcasecount")
                    results.passed = _int_attr(el.attrib, "passed")
                    results.failed = _int_attr(el.attrib, "failed")
                    results.skipped = _int_attr(el.attrib, "skipped")
                    results.inconclusive = _int_attr(el.attrib, "inconclusive")
                    seen_root = True
                elif event == "end" and el.tag == "test-case":
                    results.cases.append(_case_from_element(el))
                    el.clear()
                elif event == "end" and el.tag in (
                        "test-suite", "test-fixture", "test-run"):
                    # Free container wrappers; children of test-case
                    # (failure/output/properties) must stay intact until the
                    # case itself is parsed.
                    el.clear()
        except ET.ParseError as exc:
            raise MalformedXml(f"{path}: {exc}")
        except OSError as exc:
            raise MalformedXml(f"{path}: unreadable: {exc}")
        if not seen_root:
            raise MalformedXml(f"{path}: no <test-run> root element")
        self._verify_totals(results)
        return results

    def _verify_totals(self, r: NUnitResults) -> None:
        names = {}
        for c in r.cases:
            names[c.fullname] = names.get(c.fullname, 0) + 1
        r.duplicates = sorted(n for n, k in names.items() if k > 1)
        non_terminal = [c for c in r.cases
                        if c.result not in self.TERMINAL_RESULTS]
        if non_terminal:
            raise InconsistentTotals(
                f"{len(non_terminal)} test-case(s) with non-terminal "
                f"result attribute (e.g. "
                f"{non_terminal[0].fullname!r}={non_terminal[0].result!r})")
        if r.total != len(r.cases):
            raise InconsistentTotals(
                f"root total {r.total} != parsed test cases "
                f"{len(r.cases)}")
        counted = r.passed + r.failed + r.skipped + r.inconclusive
        if counted != r.total:
            raise InconsistentTotals(
                f"passed+failed+skipped+inconclusive {counted} != total "
                f"{r.total}")
        # Reconcile each root counter with an independent recount of the
        # parsed cases — a root that claims failed=0 over a Failed case
        # must never certify a PASS.
        recount = {k: 0 for k in self.TERMINAL_RESULTS}
        for c in r.cases:
            recount[c.result] += 1
        if (recount["Passed"] != r.passed or recount["Failed"] != r.failed
                or recount["Skipped"] != r.skipped
                or recount["Inconclusive"] != r.inconclusive):
            raise InconsistentTotals(
                f"root counters p={r.passed}/f={r.failed}/s={r.skipped}/"
                f"i={r.inconclusive} contradict case recount {recount}")
        # The root result attribute must agree with the recount too —
        # in both directions — and only recognized terminal values are
        # accepted; an exotic root label can never launder the cases.
        root_result = r.root_attrs.get("result", "")
        if root_result not in ("Passed", "Failed", "Error",
                               "Skipped", "Inconclusive"):
            raise InconsistentTotals(
                f"unrecognized root result={root_result!r}")
        if root_result in ("Failed", "Error") and recount["Failed"] == 0:
            raise InconsistentTotals(
                f"root result={root_result!r} but no Failed test-case "
                f"present")
        if root_result == "Passed" and recount["Failed"] > 0:
            raise InconsistentTotals(
                "root result='Passed' but Failed test-cases present")
        if root_result in ("Skipped", "Inconclusive") \
                and recount["Failed"] > 0:
            raise InconsistentTotals(
                f"root result={root_result!r} but Failed test-cases "
                f"present")


def is_stale(path, not_before_mtime: float) -> bool:
    """XML older than the run start must not close the run."""
    try:
        return os.stat(path).st_mtime < not_before_mtime
    except OSError:
        return True
