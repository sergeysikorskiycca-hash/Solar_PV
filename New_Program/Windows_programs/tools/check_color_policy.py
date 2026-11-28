#!/usr/bin/env python3
"""Reject color literals outside the two approved theme JSON files."""

from __future__ import annotations

import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
APPROVED_THEME_FILES = {
    Path("themes/system/colors.json"),
    Path("themes/workspace/colors.json"),
}
IGNORED_DIRS = {
    ".git", ".venv", "venv", "__pycache__", "bin", "obj",
    "node_modules", "dist", "build", "publish", "coverage",
}
SOURCE_SUFFIXES = {
    ".cs", ".xaml", ".axaml", ".razor", ".cshtml",
    ".css", ".scss", ".sass", ".less",
    ".html", ".htm", ".js", ".jsx", ".ts", ".tsx",
    ".vue", ".svelte", ".svg", ".qml",
    ".py", ".json", ".xml", ".config",
}

HEX = r"#[0-9a-fA-F]{3,8}(?![0-9a-fA-F])"
FUNCTIONAL = r"\b(?:rgba?|hsla?)\s*\("
CSS_NAMED = (
    r"(?:transparent|currentColor|black|white|red|green|blue|yellow|"
    r"orange|purple|pink|gray|grey|silver|maroon|navy|teal|olive|lime|"
    r"aqua|cyan|fuchsia|magenta|coral|tomato|gold|indigo|violet|"
    r"salmon|plum|orchid|khaki|beige|ivory|tan|chocolate|crimson|"
    r"darkred|darkblue|darkgreen|darkgray|darkgrey|lightgray|lightgrey)"
)
PROPERTY = (
    r"(?:color|background(?:-color)?|foreground|fill|stroke|border(?:-color)?|"
    r"outline(?:-color)?|caret-color|text-decoration-color|"
    r"backgroundColor|foregroundColor|borderColor|fillColor|strokeColor)"
)
PATTERNS = [
    re.compile(HEX),
    re.compile(FUNCTIONAL, re.IGNORECASE),
    re.compile(r"\b(?:Color|Brushes|Colors)\s*\.\s*[A-Za-z]+\b"),
    re.compile(r"\\b(?:Color\\.From(?:Argb|Rgb|Rgba|ScRgb|Name|Hex)|ColorTranslator\\.FromHtml)\\s*\\(", re.IGNORECASE),
    re.compile(rf"\b{PROPERTY}\s*[:=]\s*['\"]?{CSS_NAMED}\b", re.IGNORECASE),
    re.compile(rf"\b{PROPERTY}\s*[:=]\s*['\"]?{HEX}", re.IGNORECASE),
    re.compile(rf"\b{PROPERTY}\s*[:=]\s*['\"]?{FUNCTIONAL}", re.IGNORECASE),
    re.compile(rf"\b(?:Background|Foreground|Fill|Stroke|Color|BorderBrush)\s*=\s*['\"](?:{CSS_NAMED}|{HEX})['\"]", re.IGNORECASE),
]


def validate_theme_files() -> list[str]:
    errors: list[str] = []
    for relative in sorted(APPROVED_THEME_FILES):
        path = ROOT / relative
        if not path.is_file():
            errors.append(f"{relative}: обязательный файл централизованной палитры отсутствует")
            continue
        try:
            data = json.loads(path.read_text(encoding="utf-8-sig"))
        except (OSError, UnicodeError, json.JSONDecodeError) as exc:
            errors.append(f"{relative}: некорректный JSON ({exc})")
            continue
        if not isinstance(data, dict) or not isinstance(data.get("colors"), dict):
            errors.append(f"{relative}: ожидается JSON-объект с объектом 'colors'")
    return errors


def scan_sources() -> list[str]:
    errors: list[str] = []
    for path in ROOT.rglob("*"):
        if not path.is_file() or path.suffix.lower() not in SOURCE_SUFFIXES:
            continue
        relative = path.relative_to(ROOT)
        if relative in APPROVED_THEME_FILES:
            continue
        if any(part in IGNORED_DIRS for part in relative.parts):
            continue
        if relative.as_posix() == "tools/check_color_policy.py":
            continue
        try:
            content = path.read_text(encoding="utf-8-sig")
        except (OSError, UnicodeError):
            # Binary or non-text assets are not parsed as source files.
            continue
        for line_number, line in enumerate(content.splitlines(), start=1):
            for pattern in PATTERNS:
                match = pattern.search(line)
                if match:
                    excerpt = match.group(0).strip()
                    errors.append(f"{relative}:{line_number}: запрещённое локальное цветовое значение: {excerpt}")
                    break
    return errors


def main() -> int:
    errors = validate_theme_files() + scan_sources()
    if errors:
        print("Проверка централизованной цветовой архитектуры: ОШИБКА")
        for error in errors:
            print(f"  - {error}")
        print("\nПеренесите цветовые значения в один из двух разрешённых файлов themes/*/colors.json.")
        return 1
    print("Проверка централизованной цветовой архитектуры: успешно.")
    print("Найдены обе центральные палитры; локальные цветовые значения не обнаружены.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
