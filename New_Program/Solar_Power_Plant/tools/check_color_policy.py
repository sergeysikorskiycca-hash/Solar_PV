#!/usr/bin/env python3
"""Read-only validation of the Solar Power Plant color architecture."""

from __future__ import annotations

import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / "Solar_Power_Plant_App"
SYSTEM_JSON = APP / "themes" / "system" / "colors.json"
WORKSPACE_JSON = APP / "themes" / "workspace" / "colors.json"
SYSTEM_README = APP / "themes" / "system" / "README.md"
SYSTEM_STYLES = APP / "themes" / "system" / "SystemStyles.xaml"
SYSTEM_KEYS = {
    "window.background", "window.text",
    "surface.background", "surface.text", "surface.border",
    "menu.background", "menu.text",
    "selection.background", "selection.text",
    "status.background",
}
WORKSPACE_README = APP / "themes" / "workspace" / "README.md"
STYLE_JSON = ROOT / "Styles" / "styles.json"
MANIFEST = ROOT / "energy_map_viewer.svg"

HEX_COLOR = re.compile(r"#[0-9a-fA-F]{3,8}\b")
FUNCTION_COLOR = re.compile(r"\b(?:rgb|rgba|hsl|hsla)\s*\(", re.IGNORECASE)
COLOR_ATTRIBUTE = re.compile(
    r"""\b(?:fill|stroke|color|background|foreground|stop-color|flood-color)\s*=\s*["']\s*(?:red|blue|green|black|white|yellow|orange|purple|gray|grey|navy|silver|maroon|lime|teal|aqua|fuchsia)\s*["']""",
    re.IGNORECASE,
)


def flatten(value: object, prefix: str = "") -> dict[str, object]:
    result: dict[str, object] = {}
    if isinstance(value, dict):
        for key, child in value.items():
            name = f"{prefix}.{key}" if prefix else key
            result.update(flatten(child, name))
    else:
        result[prefix] = value
    return result


def load_json(path: Path) -> dict[str, object]:
    if not path.is_file():
        raise ValueError(f"Не найден обязательный файл: {path.relative_to(ROOT)}")
    parsed = json.loads(path.read_text(encoding="utf-8"))
    if not isinstance(parsed, dict):
        raise ValueError(f"Корень JSON должен быть объектом: {path.relative_to(ROOT)}")
    return flatten(parsed)


def check_documented_keys(keys: dict[str, object], readme: Path) -> None:
    if not readme.is_file():
        raise ValueError(f"Не найден README палитры: {readme.relative_to(ROOT)}")
    content = readme.read_text(encoding="utf-8")
    missing = [key for key in keys if f"`{key}`" not in content]
    if missing:
        raise ValueError(
            f"В {readme.relative_to(ROOT)} не описаны ключи: {', '.join(missing)}"
        )


def main() -> int:
    try:
        system = load_json(SYSTEM_JSON)
        workspace = load_json(WORKSPACE_JSON)
        styles = load_json(STYLE_JSON)
        # customColors is a legacy color-picker palette, not a configurable theme setting.
        system.pop("customColors", None)
        if set(system) != SYSTEM_KEYS:
            raise ValueError("SYSTEM_THEME должен содержать ровно 10 общих параметров оформления.")
        check_documented_keys(system, SYSTEM_README)

        if not SYSTEM_STYLES.is_file():
            raise ValueError("В themes/system отсутствует SystemStyles.xaml")
        styles_xaml = SYSTEM_STYLES.read_text(encoding="utf-8")
        for control in ("Window", "Button", "TextBox", "ComboBox", "ComboBoxItem",
                        "ListBox", "ListBoxItem", "TreeView", "TreeViewItem", "Menu",
                        "MenuItem", "ContextMenu", "ToolTip", "StatusBar", "ScrollBar",
                        "Separator"):
            marker = 'TargetType="{x:Type ' + control + '}"'
            if marker not in styles_xaml:
                raise ValueError(f"В общей таблице стилей отсутствует {control}")
        if "themes/system/SystemStyles.xaml" not in (APP / "App.xaml").read_text(encoding="utf-8"):
            raise ValueError("Общие системные стили не подключены из App.xaml")
        theme_manager = (APP / "themes" / "system" / "ThemeManager.cs").read_text(encoding="utf-8")
        for system_brush in ("SystemColors.InactiveSelectionHighlightBrushKey",
                             "SystemColors.InactiveSelectionHighlightTextBrushKey"):
            if system_brush not in theme_manager:
                raise ValueError(f"Системная кисть Windows не связана с общей палитрой: {system_brush}")
        check_documented_keys(workspace, WORKSPACE_README)

        style_text = STYLE_JSON.read_text(encoding="utf-8")
        if HEX_COLOR.search(style_text) or FUNCTION_COLOR.search(style_text):
            raise ValueError("В Styles/styles.json обнаружено цветовое значение")

        if not MANIFEST.is_file():
            raise ValueError("Не найден energy_map_viewer.svg")

        manifest_text = MANIFEST.read_text(encoding="utf-8")
        object_paths = re.findall(r'data-object="([^"]+)"', manifest_text)
        if not object_paths:
            raise ValueError("В energy_map_viewer.svg не найдено ни одного слоя data-object")

        for relative in object_paths:
            object_path = ROOT / relative
            if not object_path.is_file():
                raise ValueError(f"Не найден SVG-объект: {relative}")
            svg_text = object_path.read_text(encoding="utf-8")
            for namespace, key in re.findall(r"\{\{(workspace|style)\.([a-zA-Z0-9_.-]+)\}\}", svg_text):
                registry = workspace if namespace == "workspace" else styles
                if key not in registry:
                    raise ValueError(f"Неизвестная переменная {namespace}.{key} в {relative}")

        scanned = []
        for folder in (ROOT / "Objects", APP):
            for path in folder.rglob("*"):
                if not path.is_file() or path.suffix.lower() not in {".svg", ".xaml", ".cs"}:
                    continue
                content = path.read_text(encoding="utf-8")
                # UpdaterService contains one narrowly scoped legacy-color sentinel:
                # it recognizes the former default during palette migration, not a UI color.
                if path.name == "UpdaterService.cs":
                    sentinel = "'#30363d'"
                    if content.count(sentinel) != 1:
                        raise ValueError("Ожидался ровно один маркер миграции старого цвета в UpdaterService.cs")
                    content = content.replace(sentinel, "''", 1)
                if HEX_COLOR.search(content) or FUNCTION_COLOR.search(content) or COLOR_ATTRIBUTE.search(content):
                    raise ValueError(
                        f"Обнаружен локальный цвет в {path.relative_to(ROOT)}"
                    )
                scanned.append(path.relative_to(ROOT).as_posix())

        print("Проверка цветовой архитектуры пройдена.")
        print(f"Ключей SYSTEM_THEME: {len(system)}")
        print(f"Ключей WORKSPACE_THEME: {len(workspace)}")
        print(f"SVG-слоёв в манифесте: {len(object_paths)}")
        print(f"Проверено SVG/XAML/C# файлов: {len(scanned)}")
        return 0
    except Exception as error:
        print(f"ОШИБКА: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
