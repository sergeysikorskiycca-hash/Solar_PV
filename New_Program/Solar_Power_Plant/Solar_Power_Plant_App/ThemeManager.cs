using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace SolarPowerPlant;

internal static class ThemeManager
{
    public static void ApplySystemPalette(ResourceDictionary resources, string palettePath)
    {
        var values = ReadPalette(palettePath);

        resources["SystemWindowBackground"] = CreateBrush(values, "window.background");
        resources["SystemWindowText"] = CreateBrush(values, "window.text");
        resources["SystemBorderBrush"] = CreateBrush(values, "window.border");
        resources["SystemMenuBackground"] = CreateBrush(values, "menu.background");
        resources["SystemMenuText"] = CreateBrush(values, "menu.text");
        resources["SystemMenuHover"] = CreateBrush(values, "menu.hover");
        resources["SystemNavigationBackground"] = CreateBrush(values, "navigation.background");
        resources["SystemNavigationText"] = CreateBrush(values, "navigation.text");
        resources["SystemNavigationSelected"] = CreateBrush(values, "navigation.selected");
        resources["SystemNavigationHover"] = CreateBrush(values, "navigation.hover");
        resources["SystemWorkspaceBackground"] = CreateBrush(values, "workspace.background");
        resources["SystemWorkspaceText"] = CreateBrush(values, "workspace.text");
        resources["SystemStatusBackground"] = CreateBrush(values, "status.background");
        resources["SystemStatusText"] = CreateBrush(values, "status.text");
    }

    private static Dictionary<string, string> ReadPalette(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Не найдена обязательная системная палитра.", path);

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        Flatten(document.RootElement, string.Empty, result);

        return result;
    }

    private static void Flatten(JsonElement element, string prefix, IDictionary<string, string> result)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                var key = string.IsNullOrEmpty(prefix) ? property.Name : $"{prefix}.{property.Name}";
                Flatten(property.Value, key, result);
            }

            return;
        }

        if (element.ValueKind == JsonValueKind.String)
        {
            result[prefix] = element.GetString() ?? throw new InvalidDataException($"Пустое значение палитры: {prefix}");
            return;
        }

        throw new InvalidDataException($"Цветовая переменная должна быть строкой: {prefix}");
    }

    private static SolidColorBrush CreateBrush(IReadOnlyDictionary<string, string> values, string key)
    {
        if (!values.TryGetValue(key, out var value))
            throw new InvalidDataException($"В системной палитре отсутствует обязательный ключ: {key}");

        if (ColorConverter.ConvertFromString(value) is not Color color)
            throw new InvalidDataException($"Некорректное значение системной палитры: {key}");

        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}