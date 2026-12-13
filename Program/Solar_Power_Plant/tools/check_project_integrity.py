#!/usr/bin/env python3
"""Read-only integrity gate for Solar Power Plant before compilation."""

from __future__ import annotations

import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / "Solar_Power_Plant_App"
REQUIRED_FILES = [
    ROOT / "README.md",
    ROOT / "COLOR_ARCHITECTURE.md",
    ROOT / "Запуск Solar Power Plant.cmd",
    ROOT / "energy_map_viewer.svg",
    ROOT / "energy_map_illustration.svg",
    ROOT / "Styles" / "styles.json",
    APP / "Solar_Power_Plant.csproj",
    APP / "App.xaml",
    APP / "App.xaml.cs",
    APP / "MainWindow.xaml",
    APP / "MainWindow.xaml.cs",
    APP / "themes" / "system" / "ThemeManager.cs",
    APP / "themes" / "system" / "ColorSettingsWindow.cs",
    APP / "themes" / "system" / "MainWindow.ColorSettings.cs",
    APP / "SceneComposer.cs",
    APP / "ObjectTrashService.cs",
    APP / "UserObjectService.cs",
    APP / "ObjectEditorWindow.cs",
    APP / "ObjectTrashWindow.xaml",
    APP / "ObjectTrashWindow.xaml.cs",
    APP / "UpdaterService.cs",
    APP / "UpdateWindow.xaml",
    APP / "UpdateWindow.xaml.cs",
    APP / "themes" / "system" / "colors.json",
    APP / "themes" / "system" / "README.md",
    APP / "themes" / "system" / "SystemStyles.xaml",
    APP / "themes" / "system" / "SystemDialog.cs",
    APP / "themes" / "workspace" / "colors.json",
    APP / "themes" / "workspace" / "README.md",
    APP / "Connections" / "README.md",
    APP / "Connections" / "ConnectionWindow.cs",
    APP / "Connections" / "Core" / "ConnectionSettings.cs",
    APP / "Connections" / "Core" / "ConnectionStatus.cs",
    APP / "Connections" / "Core" / "IConnectionTransport.cs",
    APP / "Connections" / "Core" / "ConnectionManager.cs",
    APP / "Connections" / "Core" / "README.md",
    APP / "Connections" / "Transports" / "USB" / "UsbPortDiscovery.cs",
    APP / "Connections" / "Transports" / "USB" / "UsbSerialConnection.cs",
    APP / "Connections" / "Transports" / "USB" / "UsbSerialPortInfo.cs",
    APP / "Connections" / "Transports" / "USB" / "README.md",
    APP / "Connections" / "Transports" / "WiFi" / "README.md",
    APP / "Connections" / "Transports" / "WiFi" / "WifiDeviceAdvertisement.cs",
    APP / "Connections" / "Transports" / "WiFi" / "WifiDiscoveryClient.cs",
    APP / "Connections" / "Transports" / "WiFi" / "WifiTcpConnection.cs",
    APP / "Connections" / "Protocol" / "ProtocolFrame.cs",
    APP / "Connections" / "Protocol" / "ProtocolFrameCodec.cs",
    APP / "Connections" / "Protocol" / "ProtocolFrameReader.cs",
    ROOT / "Firmware" / "Switchboard" / "README.md",
    ROOT / "Firmware" / "Switchboard" / "Core" / "README.md",
    ROOT / "Firmware" / "Switchboard" / "Drivers" / "DS3231" / "README.md",
    ROOT / "Firmware" / "Switchboard" / "Sensors" / "README.md",
    ROOT / "Firmware" / "Switchboard" / "Communication" / "Protocol" / "README.md",
    ROOT / "Firmware" / "Switchboard" / "Communication" / "USB" / "README.md",
    ROOT / "Firmware" / "Switchboard" / "Network" / "AccessPoint" / "README.md",
    ROOT / "Firmware" / "Switchboard" / "Network" / "Router" / "README.md",
    ROOT / "Firmware" / "Switchboard" / "Network" / "Discovery" / "README.md",
    ROOT / "Firmware" / "Switchboard" / "Network" / "TcpServer" / "README.md",
    ROOT / "Firmware" / "Switchboard" / "Configuration" / "README.md",
    ROOT / "Firmware" / "ESP8266_Gateway" / "README.md",
    ROOT / "Firmware" / "Sensor" / "README.md",
    ROOT / "Documentation" / "Communication_Protocol" / "Protocol_v1.md",
    ROOT / "Documentation" / "Network_Architecture" / "README.md",
    ROOT / "Documentation" / "Hardware" / "DS3231_Wemos_D1_mini.md",
    APP / "Connections" / "Devices" / "ESP8266" / "README.md",
    APP / "Connections" / "Devices" / "ESP32" / "README.md",
    APP / "Connections" / "Protocol" / "README.md",
    APP / "Connections" / "Sensors" / "README.md",
    APP / "Connections" / "Diagnostics" / "README.md",
]
TOKEN = re.compile(r"\{\{(workspace|style)\.([a-zA-Z0-9_.-]+)\}\}")
EXPECTED_OBJECTS = {
    "Background.svg", "House.svg", "Solar_Panel_1.svg", "Solar_Panel_2.svg",
    "Inverter.svg", "Battery.svg", "Power_Grid.svg",
    "Energy_Flow_House.svg", "Energy_Flow_Grid.svg",
    "Energy_Flow_Solar_1.svg", "Energy_Flow_Solar_2.svg",
    "Energy_Flow_Battery_Red.svg", "Energy_Flow_Battery_Green.svg",
}


def fail(message: str) -> None:
    raise ValueError(message)


def flatten(value: object, prefix: str = "") -> dict[str, object]:
    result: dict[str, object] = {}
    if isinstance(value, dict):
        for key, child in value.items():
            name = f"{prefix}.{key}" if prefix else key
            result.update(flatten(child, name))
    else:
        result[prefix] = value
    return result


def read_json(path: Path) -> dict[str, object]:
    try:
        value = json.loads(path.read_text(encoding="utf-8-sig"))
    except Exception as error:
        fail(f"JSON повреждён или не читается ({path.relative_to(ROOT)}): {error}")
    if not isinstance(value, dict):
        fail(f"Корень JSON должен быть объектом: {path.relative_to(ROOT)}")
    return flatten(value)


def main() -> int:
    try:
        for path in REQUIRED_FILES:
            if not path.is_file():
                fail(f"Отсутствует обязательный файл: {path.relative_to(ROOT)}")

        app_project = ET.parse(APP / "Solar_Power_Plant.csproj").getroot()
        target = app_project.findtext(".//TargetFramework")
        if target != "net10.0-windows":
            fail(f"Ожидался TargetFramework net10.0-windows, найдено: {target}")

        system = read_json(APP / "themes" / "system" / "colors.json")
        workspace = read_json(APP / "themes" / "workspace" / "colors.json")
        styles = read_json(ROOT / "Styles" / "styles.json")
        # customColors is a legacy color-picker palette, not a configurable theme setting.
        system.pop("customColors", None)
        expected_system = {
            "window.background", "window.text",
            "surface.background", "surface.text", "surface.border",
            "menu.background", "menu.text",
            "selection.background", "selection.text",
            "status.background",
        }
        if set(system) != expected_system:
            fail("SYSTEM_THEME должен содержать ровно 10 общих параметров оформления.")
        if not workspace:
            fail("Рабочая цветовая палитра пуста.")
        if not styles:
            fail("Файл Styles/styles.json пуст.")
        if "shadow.color" not in workspace:
            fail("В рабочей палитре отсутствует централизованный цвет тени объекта: shadow.color")
        for theme in ("blue", "green", "orange", "red", "light"):
            for part in ("background", "outline", "text", "accent"):
                key = f"user_objects.{theme}.{part}"
                if key not in workspace:
                    fail(f"В рабочей палитре отсутствует цвет пользовательских объектов: {key}")
        if "user_objects.handle" not in workspace:
            fail("В рабочей палитре отсутствует цвет маркера изменения размера: user_objects.handle")
        for key in ("user-objects.border-width", "user-objects.corner-radius",
                    "user-objects.button-radius", "user-objects.title-size", "user-objects.value-size"):
            if key not in styles:
                fail(f"В Styles/styles.json отсутствует параметр пользовательских объектов: {key}")

        manifest_path = ROOT / "energy_map_viewer.svg"
        manifest = ET.parse(manifest_path).getroot()
        if not manifest.tag.endswith("svg"):
            fail("Корневой элемент energy_map_viewer.svg не является SVG.")

        layers = [node for node in manifest.iter() if "data-object" in node.attrib]
        if not layers:
            fail("В манифесте не найдено ни одного слоя data-object.")

        referenced = set()
        for layer in layers:
            relative = layer.attrib["data-object"].strip().replace("\\", "/")
            if not relative or Path(relative).is_absolute():
                fail(f"Путь объекта должен быть относительным: {relative!r}")
            candidate = (ROOT / relative).resolve()
            try:
                candidate.relative_to(ROOT.resolve())
            except ValueError:
                fail(f"Путь объекта выходит за пределы проекта: {relative}")
            if not candidate.is_file() or candidate.suffix.lower() != ".svg":
                fail(f"SVG-объект отсутствует или имеет неверный тип: {relative}")
            referenced.add(candidate.name)
            try:
                ET.parse(candidate)
            except Exception as error:
                fail(f"SVG повреждён ({relative}): {error}")
            content = candidate.read_text(encoding="utf-8")
            for namespace, key in TOKEN.findall(content):
                registry = workspace if namespace == "workspace" else styles
                if key not in registry:
                    fail(f"Неизвестная переменная {namespace}.{key} в {relative}")

        missing_objects = sorted(EXPECTED_OBJECTS - referenced)
        if missing_objects:
            fail("В манифесте отсутствуют обязательные объекты: " + ", ".join(missing_objects))

        expected_selectable = EXPECTED_OBJECTS - {"Background.svg"}
        selectable = set()
        for layer in layers:
            object_name = Path(layer.attrib["data-object"].replace("\\", "/")).name
            hit_box = layer.attrib.get("data-hit-box")
            if hit_box:
                for box in hit_box.split(";"):
                    parts = [part.strip() for part in box.split(",")]
                    if len(parts) != 4:
                        fail(f"Область выбора должна содержать x,y,width,height: {object_name}")
                    try:
                        x, y, width, height = (float(part) for part in parts)
                    except ValueError:
                        fail(f"Область выбора содержит нечисловые координаты: {object_name}")
                    if width <= 0 or height <= 0:
                        fail(f"Область выбора имеет нулевой или отрицательный размер: {object_name}")
                selectable.add(object_name)
        if selectable != expected_selectable:
            fail("Набор областей выбора объектов не совпадает с ожидаемым: " +
                 ", ".join(sorted(selectable)))

        app_xaml = (APP / "App.xaml").read_text(encoding="utf-8")
        if "themes/system/SystemStyles.xaml" not in app_xaml:
            fail("Единые системные стили не подключены глобально из App.xaml.")
        system_dialog = (APP / "themes" / "system" / "SystemDialog.cs").read_text(encoding="utf-8")
        if "internal static class SystemDialog" not in system_dialog or "public static MessageBoxResult Show" not in system_dialog or "ShowDialog()" not in system_dialog:
            fail("Не найден общий WPF-диалог приложения.")
        for source_file in APP.rglob("*.cs"):
            if "MessageBox.Show(" in source_file.read_text(encoding="utf-8"):
                fail(f"Нативный MessageBox остался вне общего стиля: {source_file.relative_to(ROOT)}")

        system_styles = (APP / "themes" / "system" / "SystemStyles.xaml").read_text(encoding="utf-8")
        for control in ("ComboBox", "ComboBoxItem", "Menu", "MenuItem", "ContextMenu",
                        "TextBox", "ListBox", "ListBoxItem", "Button", "ToolTip",
                        "ScrollBar", "StatusBar"):
            marker = 'TargetType="{x:Type ' + control + '}"'
            if marker not in system_styles:
                fail(f"В общей таблице стилей отсутствует {control}.")

        for path in [APP / "App.xaml", APP / "MainWindow.xaml", APP / "themes" / "system" / "SystemStyles.xaml"]:
            try:
                ET.parse(path)
            except Exception as error:
                fail(f"XAML/XML повреждён ({path.relative_to(ROOT)}): {error}")

        launcher = (ROOT / "Запуск Solar Power Plant.cmd").read_text(encoding="utf-8-sig")
        if "Solar_Power_Plant.exe" not in launcher:
            fail("Файл запуска не указывает на Solar_Power_Plant.exe.")
        if "Solar_Power_Plant_App\\publish\\win-x64" in launcher:
            fail("Файл запуска использует старую вложенную структуру публикации.")

        updater = (APP / "UpdaterService.cs").read_text(encoding="utf-8")
        updater_contract = [
            'solar-power-plant-v',
            'Solar-Power-Plant-win-x64.zip',
            'Solar-Power-Plant-win-x86.zip',
            'Environment.Is64BitProcess',
            'Solar_Power_Plant.exe',
            'SHA256.HashData',
            'ConfirmSuccessfulStartup',
            'new UTF8Encoding(true)',
            'Data',
            'Backups',
            'Save-UserObjects',
            'Restore-UserObjects',
            'User_*.svg',
        ]
        missing_contract = [item for item in updater_contract if item not in updater]
        if missing_contract:
            fail("В обновляторе отсутствуют обязательные механизмы: " + ", ".join(missing_contract))

        update_window = (APP / "UpdateWindow.xaml").read_text(encoding="utf-8")
        if 'Click="Check_Click"' not in update_window or 'Click="Rollback_Click"' not in update_window:
            fail("Окно обновления не содержит кнопки проверки и ручного отката.")

        main_window = (APP / "MainWindow.xaml").read_text(encoding="utf-8")
        if 'Click="Update_Click"' not in main_window:
            fail("В меню «Справка» отсутствует вход в окно обновления.")
        if 'Click="Connections_Click"' not in main_window:
            fail("В меню «Проект» отсутствует окно подключений.")
        for required_ui in [
            'MouseLeftButtonDown="SceneCanvas_MouseLeftButtonDown"',
            'x:Name="ObjectTree"',
            'x:Name="ObjectDetailsPanel"',
            'x:Name="ObjectNameInput"',
            'Click="RenameObject_Click"',
            'Click="DeleteSelectedObject_Click"',
            'Click="OpenTrash_Click"',
            'Click="AddObject_Click"',
            'Click="OpenColorSettings_Click"',
            'Click="EditSelectedObject_Click"',
            'MouseMove="SceneCanvas_MouseMove"',
            'MouseLeftButtonUp="SceneCanvas_MouseLeftButtonUp"',
        ]:
            if required_ui not in main_window:
                fail(f"В главном окне отсутствует элемент выбора/переименования объекта: {required_ui}")
        main_code = (APP / "MainWindow.xaml.cs").read_text(encoding="utf-8")
        if "Connections_Click" not in main_code or "new ConnectionWindow" not in main_code:
            fail("Окно подключений не связано с главным меню.")
        if "UpdaterService.ConfirmSuccessfulStartup()" not in main_code:
            fail("После загрузки сцены не подтверждается успешный запуск новой версии.")
        if "Сцена не загружена." not in main_code or "Close();" not in main_code:
            fail("При ошибке загрузки сцены приложение должно сообщить о проблеме и закрыть пустое окно.")
        for required_behavior in [
            "SceneComposer.BuildLayers",
            "DrawRaisedObject",
            "SKBlendMode.SrcIn",
            "Translate(-8, -8)",
            'GetProperty("shadow").GetProperty("color")',
            "SaveObjectNames",
            "object-names.json",
            "HitBounds.Any",
            "ObjectTrashService",
            "UserObjectService",
            "AddObject_Click",
            "EditSelectedObject_Click",
            "SceneCanvas_MouseMove",
            "Math.Clamp",
            "_userObjects.Save",
            "IsUserCreated",
            "MoveToTrash",
            "ReloadScene",
        ]:
            if required_behavior not in main_code:
                fail(f"В главном окне отсутствует механизм работы с объектами: {required_behavior}")
        color_settings = (APP / "themes" / "system" / "ColorSettingsWindow.cs").read_text(encoding="utf-8")
        if "ThemeManager.ReadSystemPalette" not in color_settings or "GetFriendlyName" not in color_settings:
            fail("Редактор системных цветов не загружает динамические параметры с русскими названиями.")
        if "ChooseColorW" not in color_settings or "ChooseColorFullOpen" not in color_settings:
            fail("Редактор системных цветов не открывает визуальный выбор цвета Windows.")
        if "TextBox" in color_settings or "Введите HEX" in color_settings:
            fail("В редакторе цветов не должно быть ручного ввода кодов цвета.")
        if "ReadDescriptions" not in color_settings or 'columns[3].Trim()' not in color_settings:
            fail("Русские названия областей должны загружаться из документации системной палитры.")
        if "parent[segments[^1]] = JsonValue.Create(ToHex(color))" not in color_settings:
            fail("Редактор системных цветов не сохраняет выбранные цвета в исходную структуру JSON.")
        color_menu = (APP / "themes" / "system" / "MainWindow.ColorSettings.cs").read_text(encoding="utf-8")
        if "OpenColorSettings_Click" not in color_menu or "ColorSettingsWindow" not in color_menu:
            fail("Пункт меню настроек цветов не связан с окном редактора.")
        theme_manager = (APP / "themes" / "system" / "ThemeManager.cs").read_text(encoding="utf-8")
        if "ToResourceKey" not in theme_manager or "AppliedResourceKeys" not in theme_manager:
            fail("ThemeManager не формирует ресурсы WPF из всех ключей системной палитры.")
        if 'AddAlias(resources, brushes, "SystemBorderBrush", "SystemSurfaceBorder");' not in theme_manager:
            fail("ThemeManager не связывает старый ресурс границ с общей системной палитрой.")

        if "Не удалось открыть редактор или создать объект:" not in main_code:
            fail("Ошибки открытия редактора нового объекта должны обрабатываться без закрытия приложения.")

        scene_composer = (APP / "SceneComposer.cs").read_text(encoding="utf-8")
        if "ParseHitBounds" not in scene_composer or "data-hit-box" not in scene_composer:
            fail("SceneComposer не обрабатывает области выбора объектов из манифеста.")
        if "UserObjectService" not in scene_composer or "LoadAll()" not in scene_composer:
            fail("SceneComposer не загружает пользовательские SVG-объекты из Data/UserObjects.")
        connection_code = (APP / "Connections" / "ConnectionWindow.cs").read_text(encoding="utf-8")
        usb_code = (APP / "Connections" / "Transports" / "USB" / "UsbPortDiscovery.cs").read_text(encoding="utf-8")
        project_file = (APP / "Solar_Power_Plant.csproj").read_text(encoding="utf-8")
        for required in ("PortSelectionMode.Automatic", "PortSelectionMode.Manual",
                         "connection-settings.json", 'Content = "ОК"',
                         "saveButton.Click += (_, _) => SaveSelection();",
                         "Hide();", "DispatcherTimer", "RefreshPortsIfChanged"):
            if required not in connection_code:
                fail(f"В окне подключений отсутствует обязательная функция: {required}")
        if "ConnectionStatus.SetDisconnected(_settings.SelectedPortName)" in connection_code:
            fail("Закрытие окна подключений не должно разрывать активное COM-соединение.")
        if "SerialPort.GetPortNames()" not in usb_code or "Win32_PnPEntity" not in usb_code:
            fail("USB-обнаружение не перечисляет COM-порты и сведения об USB-устройствах.")
        if "VID_1A86&PID_7523" not in usb_code or "VID_10C4&PID_EA60" not in usb_code:
            fail("Автоматическое распознавание не учитывает распространённые USB-UART адаптеры.")
        if "System.IO.Ports" not in project_file or "System.Management" not in project_file:
            fail("В проекте отсутствуют зависимости для COM-портов и USB-идентификации.")
        serial_connection = (APP / "Connections" / "Transports" / "USB" / "UsbSerialConnection.cs").read_text(encoding="utf-8")
        for required in ("UsbSerialConnection", "SerialPort", "IConnectionTransport", "ConnectAsync", "SendAsync",
                         "DataReceived", "DtrEnable = false", "RtsEnable = false", "ReadAvailableBytes", "BytesToRead"):
            if required not in serial_connection:
                fail(f"USB-соединение не содержит обязательный механизм безопасного чтения: {required}")
        for required in ("Подключиться", "Отключиться", "LimeGreen", "Firebrick", "ConnectionManager",
                         "115200", "EnsureConnectionStillSelected"):
            if required not in connection_code:
                fail(f"В окне подключений отсутствует индикатор или управление COM-соединением: {required}")
        for required in ("ReadAvailableBytes", "ConnectAsync", "SendAsync"):
            if required not in serial_connection:
                fail(f"USB-канал не использует общий транспорт: {required}")
        if "_port.Write(bytes" not in serial_connection:
            fail("USB-канал должен отправлять только сформированный кадр общего протокола.")
        if ".Write(" in connection_code:
            fail("Окно подключений не должно обращаться к низкоуровневой записи транспорта напрямую.")
        connection_manager = (APP / "Connections" / "Core" / "ConnectionManager.cs").read_text(encoding="utf-8")
        for required in ("IConnectionTransport", "ProtocolFrameReader", '"IDENTIFY"', "SendFrameAsync", "ProtocolFrameCodec.Encode"):
            if required not in connection_manager:
                fail(f"Единый менеджер подключений не содержит механизм: {required}")
        protocol_codec = (APP / "Connections" / "Protocol" / "ProtocolFrameCodec.cs").read_text(encoding="utf-8")
        protocol_reader = (APP / "Connections" / "Protocol" / "ProtocolFrameReader.cs").read_text(encoding="utf-8")
        for required in ("CRC-32", "0xEDB88320u", "MaximumFrameBytes", '"crc32"', '"timestamp"'):
            if required not in protocol_codec:
                fail(f"В кодеке протокола отсутствует механизм: {required}")
        if "ProtocolFrameCodec.Decode" not in protocol_reader or "MaximumFrameBytes" not in protocol_reader:
            fail("Потоковый парсер не проверяет кадры и максимальную длину.")
        wifi_discovery = (APP / "Connections" / "Transports" / "WiFi" / "WifiDiscoveryClient.cs").read_text(encoding="utf-8")
        wifi_tcp = (APP / "Connections" / "Transports" / "WiFi" / "WifiTcpConnection.cs").read_text(encoding="utf-8")
        if "DiscoveryPort = 8766" not in wifi_discovery or "SPP_DISCOVER/1" not in wifi_discovery:
            fail("UDP discovery не использует согласованный порт и сигнатуру.")
        if "port = 8765" not in wifi_tcp or "IConnectionTransport" not in wifi_tcp:
            fail("Wi-Fi TCP транспорт не использует общий контракт и согласованный порт.")
        main_clock = (APP / "MainWindow.xaml").read_text(encoding="utf-8")
        if 'x:Name="DeviceClockText"' not in main_clock or main_clock.index('x:Name="DeviceClockText"') > main_clock.index('x:Name="ConnectionStatusLamp"'):
            fail("Часы DS3231 должны отображаться слева от индикатора соединения.")
        if ("DeviceTimeUtc" not in main_code or "DeviceTimeReceivedTimestamp" not in main_code
                or "Stopwatch.GetElapsedTime" not in main_code or "ToLocalTime()" not in main_code
                or "_deviceClockTimer" not in main_code):
            fail("Главное окно не отображает RTC-время контроллера по монотонному времени.")
        if "DateTimeOffset.UtcNow" in main_code:
            fail("Системное время ПК не должно использоваться вместо показаний DS3231 в главном окне.")
        for required in ("ProcessProtocolFrame", "ConnectionManager", "DiscoverWifiDevicesAsync",
                         "ConnectSelectedWifiDeviceAsync", "WifiTcpConnection", "PreferredTransport.WiFi",
                         "ConnectSelectedPortAsync"):
            if required not in connection_code:
                fail(f"Окно подключений не реализует общий протокол или Wi-Fi канал: {required}")
        if "DeviceId" not in connection_code or "LastKnownDeviceAddress" not in connection_code:
            fail("Настройки не сохраняют стабильную идентичность Wi-Fi контроллера и его последний адрес.")
        if "Firmware" not in (ROOT / "README.md").read_text(encoding="utf-8") or "Documentation" not in (ROOT / "README.md").read_text(encoding="utf-8"):
            fail("README проекта не описывает раздельные Firmware и Documentation.")


        app_code = (APP / "App.xaml.cs").read_text(encoding="utf-8")
        if "ConfigureStartupConfirmation(e.Args)" not in app_code:
            fail("Приложение не обрабатывает аргумент подтверждения запуска обновления.")

        print("Проверка целостности проекта пройдена.")
        print(f"Обязательных файлов: {len(REQUIRED_FILES)}")
        print(f"SVG-объектов проверено: {len(referenced)}")
        print(f"Ссылок на переменные проверено: {sum(len(TOKEN.findall((ROOT / 'Objects' / name).read_text(encoding='utf-8'))) for name in referenced)}")
        print("Проверены JSON, SVG, XAML, пути объектов и файл запуска.")
        return 0
    except Exception as error:
        print(f"ОШИБКА ПРОВЕРКИ ПРОЕКТА: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
