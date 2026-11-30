using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace ExplorerTemplate;

internal static class ThemeManager
{

    public static void Load()
    {
        LoadPalette(Path.Combine(AppContext.BaseDirectory, "themes", "system", "colors.json"), "System.");
        LoadPalette(Path.Combine(AppContext.BaseDirectory, "themes", "workspace", "colors.json"), "Workspace.");
    }

    private static void LoadPalette(string filePath, string resourcePrefix)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException($"Не найден обязательный файл цветовой палитры: {filePath}", filePath);

        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(filePath));
        if (!document.RootElement.TryGetProperty("colors", out JsonElement colors) ||
            colors.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"Файл палитры имеет неверную структуру: {filePath}");

        foreach (JsonProperty entry in colors.EnumerateObject())
        {
            if (entry.Value.ValueKind != JsonValueKind.String)
                throw new InvalidDataException($"Цветовая переменная '{entry.Name}' должна содержать строку.");

            object? parsed = ColorConverter.ConvertFromString(entry.Value.GetString());
            if (parsed is not Color color)
                throw new InvalidDataException($"Не удалось прочитать цветовую переменную '{entry.Name}'.");

            Application.Current.Resources[resourcePrefix + entry.Name] = new SolidColorBrush(color);
            Application.Current.Resources[resourcePrefix + entry.Name + ".Color"] = color;
        }
    }
}
