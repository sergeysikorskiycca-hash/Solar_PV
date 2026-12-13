using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace GPTWorkstation.Services;

public static class ThemeManager
{
    public static void Load(Application application)
    {
        LoadPalette(application, Path.Combine(AppContext.BaseDirectory,
            "themes", "system", "colors.json"), "System.");
        LoadPalette(application, Path.Combine(AppContext.BaseDirectory,
            "themes", "workspace", "colors.json"), "Workspace.");
    }

    private static void LoadPalette(Application application, string path, string prefix)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException(
                $"Не найдена центральная палитра оформления: {path}", path);

        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
        if (!document.RootElement.TryGetProperty("colors", out JsonElement colors) ||
            colors.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"Неверная структура центральной палитры: {path}");

        foreach (JsonProperty entry in colors.EnumerateObject())
        {
            string value = entry.Value.GetString()
                ?? throw new InvalidDataException($"Пустое значение палитры: {entry.Name}");
            object? parsed = ColorConverter.ConvertFromString(value);
            if (parsed is not Color color)
                throw new InvalidDataException($"Не удалось разобрать параметр палитры: {entry.Name}");

            var brush = new SolidColorBrush(color);
            brush.Freeze();
            application.Resources[prefix + entry.Name] = brush;
            application.Resources[prefix + entry.Name + ".Color"] = color;
        }
    }
}
