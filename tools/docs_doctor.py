#!/usr/bin/env python3
"""Docs-as-Code guard for a project's documentation ("Safe" + "Shelf").

Usage:
    python3 Tools/docs_doctor.py            # check structure, canvas, noise, safe manifest
    python3 Tools/docs_doctor.py freeze     # write docs/.safe_manifest.json (protects the Safe set)
    python3 Tools/docs_doctor.py canvas     # validate docs/ROADMAP.canvas only
    python3 Tools/docs_doctor.py --json     # machine readable result

Exit code 0 = everything required is present. Exit code 1 = a Safe file is
missing / structure or canvas is broken. Warnings never change the exit code.

Stdlib only. Works in git and non-git projects.
"""
from __future__ import annotations

import hashlib
import json
import os
import re
import sys

REQUIRED_DIRS = [
    "docs",
    "docs/00_overview",
    "docs/01_mechanics",
    "docs/02_ui_screens",
    "docs/03_architecture",
    "docs/04_qa_spec",
    "docs/05_decisions",
    "docs/archive",
    "docs/evidence",
]
REQUIRED_FILES = [
    "docs/README.md",
    "docs/00_overview/README.md",
    "docs/03_architecture/ARCHITECTURE.md",
    "docs/04_qa_spec/TEST_PLAN.md",
    "docs/05_decisions/README.md",
    "docs/ROADMAP.canvas",
]

ROOT_ALLOWED = {
    "README.md", "AGENTS.md", "PROJECT_MAP.md", "BIBLE.md", "MASTER_PLAN.md",
    "CHANGELOG.md", "LICENSE.md", "LICENSE", "THIRD_PARTY_NOTICES.md",
    "CLAUDE.md", "DOCUMENTATION.md", "GAME_BIBLE.md", "MASTER-PLAN.md",
    "HANDOFF.md",  # allowed when the project's own validators/manifests require it
}
ROOT_NOISE = re.compile(
    r"(?i)(handoff|_qa|qa_|report|evidence|audit|verdict|checkpoint|research|"
    r"parity|diff|status|tasks|blocked|snapshot|before.?after|final_report)"
)

MANIFEST = "docs/.safe_manifest.json"


def sha256(path: str) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as fh:
        for chunk in iter(lambda: fh.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


def read_text(path: str) -> str:
    try:
        with open(path, "r", encoding="utf-8", errors="replace") as fh:
            return fh.read()
    except OSError:
        return ""


class Result:
    def __init__(self) -> None:
        self.fail: list[str] = []
        self.warn: list[str] = []
        self.ok: list[str] = []

    def f(self, msg: str) -> None:
        self.fail.append(msg)

    def w(self, msg: str) -> None:
        self.warn.append(msg)

    def o(self, msg: str) -> None:
        self.ok.append(msg)


def check_structure(root: str, res: Result) -> None:
    for d in REQUIRED_DIRS:
        if not os.path.isdir(os.path.join(root, d)):
            res.f(f"missing directory {d}/")
    for f in REQUIRED_FILES:
        if not os.path.isfile(os.path.join(root, f)):
            res.f(f"missing Safe file {f}")
    for f in REQUIRED_FILES:
        p = os.path.join(root, f)
        if os.path.isfile(p) and os.path.getsize(p) < 120:
            res.w(f"{f} looks empty (<120 bytes)")

    # No loose .md inside docs/ root except the index.
    docs = os.path.join(root, "docs")
    if os.path.isdir(docs):
        for name in sorted(os.listdir(docs)):
            full = os.path.join(docs, name)
            if os.path.isfile(full) and name.lower().endswith(".md") and name != "README.md":
                res.f(f"loose file docs/{name} - move it into a numbered section or docs/archive/")

    # Root noise.
    for name in sorted(os.listdir(root)):
        full = os.path.join(root, name)
        if not os.path.isfile(full) or not name.lower().endswith(".md"):
            continue
        if name in ROOT_ALLOWED:
            continue
        if ROOT_NOISE.search(name):
            res.f(f"root noise file {name} - belongs in docs/archive/ or docs/04_qa_spec/")


def check_canvas(root: str, res: Result) -> None:
    path = os.path.join(root, "docs/ROADMAP.canvas")
    if not os.path.isfile(path):
        return
    try:
        with open(path, "r", encoding="utf-8") as fh:
            data = json.load(fh)
    except (OSError, json.JSONDecodeError) as exc:
        res.f(f"docs/ROADMAP.canvas is not valid JSON: {exc}")
        return
    if not isinstance(data, dict):
        res.f("docs/ROADMAP.canvas root must be an object with nodes/edges")
        return
    nodes = data.get("nodes")
    edges = data.get("edges")
    if not isinstance(nodes, list) or not isinstance(edges, list):
        res.f("docs/ROADMAP.canvas needs both 'nodes' and 'edges' arrays")
        return
    if len(nodes) < 6:
        res.f(f"ROADMAP canvas has {len(nodes)} nodes - a milestone map needs at least 6")
    if len(edges) < 5:
        res.f(f"ROADMAP canvas has {len(edges)} edges - dependencies between milestones are required")
    ids = set()
    for n in nodes:
        if not isinstance(n, dict):
            res.f("canvas node is not an object")
            continue
        nid = n.get("id")
        if not nid or nid in ids:
            res.f(f"canvas node with missing/duplicate id: {nid!r}")
        ids.add(nid)
        if n.get("type") != "text":
            res.f(f"canvas node {nid!r} must have type 'text'")
        if not isinstance(n.get("text"), str) or not n["text"].strip():
            res.f(f"canvas node {nid!r} has no text")
        for key in ("x", "y", "width", "height"):
            if not isinstance(n.get(key), (int, float)):
                res.f(f"canvas node {nid!r} missing numeric {key}")
        color = n.get("color")
        if color is not None and color not in {"1", "2", "3", "4", "5", "6"}:
            res.f(f"canvas node {nid!r} has invalid color {color!r} (allowed 1..6 or absent)")
    seen_edges = set()
    for e in edges:
        if not isinstance(e, dict):
            res.f("canvas edge is not an object")
            continue
        eid = e.get("id")
        if not eid or eid in seen_edges:
            res.f(f"canvas edge with missing/duplicate id: {eid!r}")
        seen_edges.add(eid)
        for side in ("fromSide", "toSide"):
            if e.get(side) not in {"top", "bottom", "left", "right"}:
                res.f(f"canvas edge {eid!r} needs {side} in top/bottom/left/right")
        if e.get("fromNode") not in ids or e.get("toNode") not in ids:
            res.f(f"canvas edge {eid!r} points at an unknown node")
    if not res.fail:
        res.o(f"canvas OK: {len(nodes)} nodes, {len(edges)} edges")


def check_links(root: str, res: Result) -> None:
    names: dict[str, list[str]] = {}
    for dirpath, dirnames, filenames in os.walk(root):
        dirnames[:] = [d for d in dirnames if d not in {
            ".git", "Library", "Temp", "obj", "build", "node_modules", "References", "REFERENCE_BIBLE",
        }]
        for fn in filenames:
            if fn.lower().endswith(".md"):
                names.setdefault(fn[:-3], []).append(os.path.join(dirpath, fn))
    docs = os.path.join(root, "docs")
    if not os.path.isdir(docs):
        return
    md_link = re.compile(r"\[[^\]]*\]\((?!https?:|mailto:|#)([^)]+)\)")
    wiki = re.compile(r"\[\[([^\]|#]+)")
    broken = 0
    for dirpath, _dirnames, filenames in os.walk(docs):
        for fn in filenames:
            if not fn.lower().endswith(".md"):
                continue
            full = os.path.join(dirpath, fn)
            text = read_text(full)
            for target in md_link.findall(text):
                target = target.split("#")[0].strip()
                if not target or target.startswith("<"):
                    continue
                if not os.path.exists(os.path.normpath(os.path.join(dirpath, target))):
                    res.w(f"dead link in {os.path.relpath(full, root)} -> {target}")
                    broken += 1
            for target in wiki.findall(text):
                base = target.strip().split("/")[-1]
                if base not in names:
                    res.w(f"wikilink without target in {os.path.relpath(full, root)} -> [[{target}]]")
                    broken += 1
    if broken == 0:
        res.o("no dead links inside docs/")


def check_manifest(root: str, res: Result) -> None:
    path = os.path.join(root, MANIFEST)
    if not os.path.isfile(path):
        res.f(f"missing {MANIFEST} - run 'python3 Tools/docs_doctor.py freeze'")
        return
    try:
        with open(path, "r", encoding="utf-8") as fh:
            data = json.load(fh)
        files = data["files"]
    except (OSError, json.JSONDecodeError, KeyError) as exc:
        res.f(f"{MANIFEST} unreadable: {exc}")
        return
    missing = []
    changed = []
    for rel, digest in sorted(files.items()):
        full = os.path.join(root, rel)
        if not os.path.isfile(full):
            missing.append(rel)
        elif sha256(full) != digest:
            changed.append(rel)
    for rel in missing:
        res.f(f"Safe file deleted: {rel} (restore it or re-freeze deliberately)")
    if changed:
        res.w(f"{len(changed)} Safe file(s) edited since freeze - re-freeze after review")
    if not missing:
        res.o(f"Safe manifest OK: {len(files)} protected files present")


def freeze(root: str) -> int:
    files: dict[str, str] = {}
    docs = os.path.join(root, "docs")
    for dirpath, _dirnames, filenames in os.walk(docs):
        rel_dir = os.path.relpath(dirpath, root)
        if any(part in {"archive", "evidence"} for part in rel_dir.split(os.sep)):
            continue
        for fn in filenames:
            if fn.startswith("."):
                continue
            full = os.path.join(dirpath, fn)
            if os.path.getsize(full) == 0:
                continue
            files[os.path.relpath(full, root)] = sha256(full)
    for rel in REQUIRED_FILES:
        full = os.path.join(root, rel)
        if os.path.isfile(full):
            files[rel] = sha256(full)
    os.makedirs(docs, exist_ok=True)
    with open(os.path.join(root, MANIFEST), "w", encoding="utf-8") as fh:
        json.dump({"version": 1, "files": dict(sorted(files.items()))}, fh, ensure_ascii=False, indent=1)
    print(f"froze {len(files)} Safe files into {MANIFEST}")
    return 0


def main(argv: list[str]) -> int:
    args = [a for a in argv[1:] if not a.startswith("--")]
    as_json = "--json" in argv
    root = os.path.abspath(os.environ.get("DOCS_ROOT") or os.getcwd())
    mode = args[0] if args else "check"
    if mode == "freeze":
        return freeze(root)
    res = Result()
    if mode in {"check", "all"}:
        check_structure(root, res)
    if mode in {"check", "canvas", "all"}:
        check_canvas(root, res)
    if mode in {"check", "all"}:
        check_manifest(root, res)
    if mode in {"check", "links", "all"}:
        check_links(root, res)
    if as_json:
        print(json.dumps({"root": root, "ok": not res.fail, "fail": res.fail,
                          "warn": res.warn, "done": res.ok}, ensure_ascii=False, indent=1))
    else:
        for msg in res.fail:
            print("FAIL:", msg)
        for msg in res.warn:
            print("WARN:", msg)
        for msg in res.ok:
            print("OK  :", msg)
        print(f"--- {len(res.fail)} fail, {len(res.warn)} warn")
    return 1 if res.fail else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
