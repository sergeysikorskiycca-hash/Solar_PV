using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace SolarPowerPlant;

internal static class ThemeManager
{
    private static readonly HashSet<string> AppliedResourceKeys = new(StringComparer.Ordinal);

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

        // Старые и новые окна используют единое имя системной кисти границ.
        if (brushes.TryGetValue("SystemWindowBorder", out var windowBorder))
        {
            if (brushes.ContainsKey("SystemBorderBrush"))
                throw new InvalidDataException("Ключ палитры конфликтует с системным ресурсом границ SystemBorderBrush.");

            resources["SystemBorderBrush"] = windowBorder;
            AppliedResourceKeys.Add("SystemBorderBrush");
        }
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
        if (result.Count == 0)
            throw new InvalidDataException("Системная палитра не содержит цветовых параметров.");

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
