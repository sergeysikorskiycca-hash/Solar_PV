#!/usr/bin/env python3
"""Enforce the two central color palettes, including encoded text resources."""

from __future__ import annotations

import base64
import binascii
import gzip
import json
import re
import sys
import zlib
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
APPROVED_THEME_FILES = {
    Path("themes/system/colors.json"),
    Path("themes/workspace/colors.json"),
}
THEME_READMES = {
    Path("themes/system/README.md"),
    Path("themes/workspace/README.md"),
}
FORBIDDEN_COLOR_STORAGE_NAMES = {
    "palette.json", "theme.json", "colors.yaml", "colors.yml",
    "colors.toml", "palette.yaml", "palette.yml", "palette.toml",
    "theme-colors.json", "color-palette.json",
}
COLOR_STORAGE_NAME_RE = re.compile(r"(?:^|[-_.])(?:colors?|palette|theme)(?:[-_.]|$)", re.IGNORECASE)
COLOR_STORAGE_SUFFIXES = {".json", ".yaml", ".yml", ".toml", ".xml", ".ini", ".cfg", ".properties"}
IGNORED_DIRS = {
    ".git", ".venv", "venv", "__pycache__", "bin", "obj",
    "node_modules", "dist", "build", "publish", "coverage",
}
SOURCE_SUFFIXES = {
    ".cs", ".xaml", ".axaml", ".razor", ".cshtml", ".resx",
    ".css", ".scss", ".sass", ".less",
    ".html", ".htm", ".js", ".jsx", ".ts", ".tsx",
    ".vue", ".svelte", ".svg", ".qml",
    ".py", ".json", ".xml", ".config", ".yaml", ".yml", ".toml",
    ".gz", ".b64",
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
    re.compile(r"\b(?:Color\.From(?:Argb|Rgb|Rgba|ScRgb|Name|Hex)|ColorTranslator\.FromHtml)\s*\(", re.IGNORECASE),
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
        elif any(not isinstance(value, str) or not value.strip() for value in data["colors"].values()):
            errors.append(f"{relative}: каждое значение colors должно быть непустой строкой")
    for relative in sorted(THEME_READMES):
        if not (ROOT / relative).is_file():
            errors.append(f"{relative}: обязательная документация палитры отсутствует")
    return errors


def validate_color_storage_names() -> list[str]:
    errors: list[str] = []
    for path in ROOT.rglob("*"):
        if not path.is_file() or any(part in IGNORED_DIRS for part in path.parts):
            continue
        relative = path.relative_to(ROOT)
        name = path.name.lower()
        if name in FORBIDDEN_COLOR_STORAGE_NAMES or (
            path.suffix.lower() in COLOR_STORAGE_SUFFIXES
            and COLOR_STORAGE_NAME_RE.search(path.stem)
            and relative not in APPROVED_THEME_FILES
        ):
            errors.append(f"{relative}: запрещён дополнительный файл-хранилище цветовых значений")
    return errors


def decode_text_asset(path: Path) -> tuple[str | None, str | None]:
    """Read plain text or decode Base64/GZip text assets before scanning."""
    try:
        raw = path.read_bytes()
    except OSError as exc:
        return None, f"не удалось прочитать ресурс ({exc})"

    if path.suffix.lower() == ".b64":
        try:
            compact = re.sub(rb"\s+", b"", raw)
            raw = base64.b64decode(compact, validate=True)
        except (binascii.Error, ValueError) as exc:
            return None, f"некорректный Base64-ресурс ({exc})"

    is_gzip = raw.startswith(b"\x1f\x8b")
    expects_gzip = path.suffix.lower() == ".gz" or path.name.lower().endswith(".gz.b64")
    if expects_gzip and not is_gzip:
        return None, "ожидался GZip-контейнер, но сигнатура не найдена"

    if is_gzip:
        try:
            raw = gzip.decompress(raw)
        except (OSError, EOFError, zlib.error) as exc:
            return None, f"не удалось распаковать GZip-ресурс ({exc})"

    try:
        return raw.decode("utf-8-sig"), None
    except UnicodeDecodeError:
        # Non-text binary assets are not source-code containers.
        return None, None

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

        content, decode_error = decode_text_asset(path)
        if decode_error:
            errors.append(f"{relative}: {decode_error}; содержимое не может быть проверено")
            continue
        if content is None:
            continue

        for line_number, line in enumerate(content.splitlines(), start=1):
            for pattern in PATTERNS:
                match = pattern.search(line)
                if match:
                    excerpt = match.group(0).strip()
                    errors.append(
                        f"{relative}:{line_number}: запрещённое локальное цветовое значение: {excerpt}"
                    )
                    break
    return errors


def validate_documented_keys() -> list[str]:
    errors: list[str] = []
    for palette_path, readme_path in (
        (Path("themes/system/colors.json"), Path("themes/system/README.md")),
        (Path("themes/workspace/colors.json"), Path("themes/workspace/README.md")),
    ):
        try:
            palette = json.loads((ROOT / palette_path).read_text(encoding="utf-8-sig"))
            readme = (ROOT / readme_path).read_text(encoding="utf-8-sig")
        except (OSError, UnicodeError, json.JSONDecodeError):
            continue
        colors = palette.get("colors", {}) if isinstance(palette, dict) else {}
        for key, value in colors.items():
            documented_row = re.compile(
                rf"\|\s*\`{re.escape(key)}\`\s*\|\s*\`{re.escape(value)}\`\s*\|"
            )
            if not documented_row.search(readme):
                errors.append(
                    f"{palette_path}: переменная '{key}' или её значение отсутствует в таблице {readme_path}"
                )
    return errors


def main() -> int:
    errors = (
        validate_theme_files()
        + validate_color_storage_names()
        + validate_documented_keys()
        + scan_sources()
    )
    if errors:
        print("Проверка централизованной цветовой архитектуры: ОШИБКА")
        for error in errors:
            print(f"  - {error}")
        print("\nПеренесите цветовые значения в один из двух разрешённых файлов themes/*/colors.json.")
        return 1
    print("Проверка централизованной цветовой архитектуры: успешно.")
    print("Подтверждены две центральные палитры, документация ключей и отсутствие локальных цветов.")
    print("Текстовые ресурсы, включая распознаваемые Base64/GZip-контейнеры, проверены.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
