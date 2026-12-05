#!/usr/bin/env python3
"""Проверка путеводителя: все локальные ссылки в PROJECT_MAP.md и AGENTS.md должны существовать.

Запуск: python3 Tools/check_project_map.py

Относительные ссылки проверяются от корня репозитория. Несуществующая
относительная ссылка — ошибка (код возврата 1), абсолютная (вне репозитория,
например общий процесс) — только предупреждение.
"""

import re
import sys
import urllib.parse
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
FILES = [ROOT / "PROJECT_MAP.md", ROOT / "AGENTS.md"]
LINK_RE = re.compile(r"\[[^\]]*\]\(([^)\s]+)\)")


def check_file(path: Path):
    errors, warnings = [], []
    if not path.exists():
        return [f"{path.name}: файл не найден"], []
    text = path.read_text(encoding="utf-8")
    for line_no, line in enumerate(text.splitlines(), start=1):
        for raw in LINK_RE.findall(line):
            target = urllib.parse.unquote(raw.split("#", 1)[0])
            if not target or target.startswith(("http://", "https://", "mailto:")):
                continue
            p = Path(target)
            full = p if p.is_absolute() else path.parent / p
            if full.exists():
                continue
            message = f"{path.name}:{line_no}: {raw}"
            (warnings if p.is_absolute() else errors).append(message)
    return errors, warnings


def main() -> int:
    errors, warnings = [], []
    for path in FILES:
        file_errors, file_warnings = check_file(path)
        errors.extend(file_errors)
        warnings.extend(file_warnings)
    for warning in warnings:
        print(f"ПРЕДУПРЕЖДЕНИЕ: {warning}")
    if errors:
        print("Битые ссылки в путеводителе:")
        for error in errors:
            print(f"  {error}")
        print("Обнови PROJECT_MAP.md/AGENTS.md в этом же изменении (см. правило в AGENTS.md).")
        return 1
    print("OK: все локальные ссылки путеводителя существуют.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
