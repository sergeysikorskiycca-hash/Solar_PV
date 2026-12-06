using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace SolarPowerPlant;

internal static class ThemeManager
{
    private static readonly HashSet<object> AppliedResourceKeys = [];

    public static void ApplySystemPalette(ResourceDictionary resources, string palettePath)
    {
        var values = ReadSystemPalette(palettePath);
        var brushes = new Dictionary<string, SolidColorBrush>(StringComparer.Ordinal);

        foreach (var (key, value) in values.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            if (ColorConverter.ConvertFromString(value) is not Color color)
                throw new InvalidDataException($"Некорректное значение системной палитры: {key}");

            var resourceKey = ToResourceKey(key);
            if (brushes.ContainsKey(resourceKey))
                throw new InvalidDataException($"Несколько ключей системной палитры преобразуются в один ресурс WPF: {resourceKey}");

            var brush = new SolidColorBrush(color);
            brush.Freeze();
            brushes.Add(resourceKey, brush);
        }

        foreach (var oldKey in AppliedResourceKeys)
            resources.Remove(oldKey);
        AppliedResourceKeys.Clear();

        foreach (var (key, brush) in brushes)
        {
            resources[key] = brush;
            AppliedResourceKeys.Add(key);
        }

        // Compatibility aliases keep existing windows on the same ten shared roles.
        AddAlias(resources, brushes, "SystemWindowBorder", "SystemSurfaceBorder");
        AddAlias(resources, brushes, "SystemBorderBrush", "SystemSurfaceBorder");
        AddAlias(resources, brushes, "SystemMenuHover", "SystemSelectionBackground");
        AddAlias(resources, brushes, "SystemNavigationBackground", "SystemSurfaceBackground");
        AddAlias(resources, brushes, "SystemNavigationText", "SystemSurfaceText");
        AddAlias(resources, brushes, "SystemNavigationSelected", "SystemSelectionBackground");
        AddAlias(resources, brushes, "SystemNavigationHover", "SystemSelectionBackground");
        AddAlias(resources, brushes, "SystemWorkspaceBackground", "SystemWindowBackground");
        AddAlias(resources, brushes, "SystemStatusText", "SystemWindowText");

        // Standard WPF popups and native control templates consume these system brushes.
        SetSystemBrush(resources, SystemColors.WindowBrushKey, brushes, "SystemSurfaceBackground");
        SetSystemBrush(resources, SystemColors.WindowTextBrushKey, brushes, "SystemSurfaceText");
        SetSystemBrush(resources, SystemColors.WindowFrameBrushKey, brushes, "SystemSurfaceBorder");
        SetSystemBrush(resources, SystemColors.ControlBrushKey, brushes, "SystemSurfaceBackground");
        SetSystemBrush(resources, SystemColors.ControlTextBrushKey, brushes, "SystemSurfaceText");
        SetSystemBrush(resources, SystemColors.MenuBrushKey, brushes, "SystemMenuBackground");
        SetSystemBrush(resources, SystemColors.MenuTextBrushKey, brushes, "SystemMenuText");
        SetSystemBrush(resources, SystemColors.HighlightBrushKey, brushes, "SystemSelectionBackground");
        SetSystemBrush(resources, SystemColors.HighlightTextBrushKey, brushes, "SystemSelectionText");
        SetSystemBrush(resources, SystemColors.InactiveSelectionHighlightBrushKey, brushes, "SystemSelectionBackground");
        SetSystemBrush(resources, SystemColors.InactiveSelectionHighlightTextBrushKey, brushes, "SystemSelectionText");
        SetSystemBrush(resources, SystemColors.ScrollBarBrushKey, brushes, "SystemSurfaceBackground");
        SetSystemBrush(resources, SystemColors.GrayTextBrushKey, brushes, "SystemSurfaceText");
    }

    private static void AddAlias(
        ResourceDictionary resources,
        IReadOnlyDictionary<string, SolidColorBrush> brushes,
        string alias,
        string source)
    {
        if (!brushes.TryGetValue(source, out var brush))
            throw new InvalidDataException($"В системной палитре отсутствует обязательный общий параметр: {source}");
        resources[alias] = brush;
        AppliedResourceKeys.Add(alias);
    }

    private static void SetSystemBrush(
        ResourceDictionary resources,
        object systemKey,
        IReadOnlyDictionary<string, SolidColorBrush> brushes,
        string source)
    {
        if (!brushes.TryGetValue(source, out var brush))
            throw new InvalidDataException($"В системной палитре отсутствует обязательный общий параметр: {source}");
        resources[systemKey] = brush;
        AppliedResourceKeys.Add(systemKey);
    }

    internal static IReadOnlyDictionary<string, string> ReadSystemPalette(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Не найдена обязательная системная палитра.", path);

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Корень системной палитры должен быть JSON-объектом.");

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        Flatten(document.RootElement, string.Empty, result);

        var required = new[]
        {
            "window.background", "window.text",
            "surface.background", "surface.text", "surface.border",
            "menu.background", "menu.text",
            "selection.background", "selection.text",
            "status.background"
        };
        var missing = required.Where(key => !result.ContainsKey(key)).ToArray();
        var extra = result.Keys.Except(required, StringComparer.Ordinal).ToArray();
        if (missing.Length > 0 || extra.Length > 0 || result.Count != 10)
            throw new InvalidDataException(
                $"Системная палитра должна содержать ровно 10 общих параметров. Не хватает: {string.Join(", ", missing)}. Лишние: {string.Join(", ", extra)}.");

        return result;
    }

    private static void Flatten(JsonElement element, string prefix, IDictionary<string, string> result)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                // User-defined Windows color-dialog swatches are metadata, not system style roles.
                if (string.IsNullOrEmpty(prefix) && property.Name == "customColors")
                    continue;

                var key = string.IsNullOrEmpty(prefix) ? property.Name : $"{prefix}.{property.Name}";
                Flatten(property.Value, key, result);
            }
            return;
        }

        if (element.ValueKind != JsonValueKind.String)
            throw new InvalidDataException($"Цветовая переменная должна быть строкой: {prefix}");

        result[prefix] = element.GetString()
            ?? throw new InvalidDataException($"Пустое значение палитры: {prefix}");
    }

    private static string ToResourceKey(string paletteKey)
    {
        var builder = new StringBuilder("System");
        var capitalizeNext = true;
        foreach (var character in paletteKey)
        {
            if (!char.IsLetterOrDigit(character))
            {
                capitalizeNext = true;
                continue;
            }
            builder.Append(capitalizeNext ? char.ToUpperInvariant(character) : character);
            capitalizeNext = false;
        }
        if (builder.Length == "System".Length)
            throw new InvalidDataException($"Некорректное имя ключа системной палитры: {paletteKey}");
        return builder.ToString();
    }
}
