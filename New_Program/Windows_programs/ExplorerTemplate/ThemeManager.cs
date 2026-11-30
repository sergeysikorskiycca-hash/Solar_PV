using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;

namespace ExplorerTemplate;

internal static class ThemeManager
{
    private static string SystemPalettePath =>
        Path.Combine(AppContext.BaseDirectory, "themes", "system", "colors.json");

    private static string WorkspacePalettePath =>
        Path.Combine(AppContext.BaseDirectory, "themes", "workspace", "colors.json");

    private static string WorkspaceReadmePath =>
        Path.Combine(AppContext.BaseDirectory, "themes", "workspace", "README.md");

    public static void Load()
    {
        LoadPalette(SystemPalettePath, "System.");
        LoadPalette(WorkspacePalettePath, "Workspace.");
    }

    public static IReadOnlyDictionary<string, string> ReadWorkspaceColors()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(WorkspacePalettePath));
        if (!document.RootElement.TryGetProperty("colors", out JsonElement colors) ||
            colors.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"Файл палитры имеет неверную структуру: {WorkspacePalettePath}");

        return colors.EnumerateObject().ToDictionary(
            entry => entry.Name,
            entry => entry.Value.GetString() ?? string.Empty,
            StringComparer.Ordinal);
    }

    internal static (string ColorsJson, string Readme) CaptureWorkspacePaletteState() =>
        (File.ReadAllText(WorkspacePalettePath), File.ReadAllText(WorkspaceReadmePath));

    internal static void RestoreWorkspacePaletteState(string colorsJson, string readme)
    {
        WriteTextAtomically(WorkspacePalettePath, colorsJson);
        WriteTextAtomically(WorkspaceReadmePath, readme);
        LoadPalette(WorkspacePalettePath, "Workspace.");
    }

    private static void WriteTextAtomically(string path, string content)
    {
        string temporaryPath = path + ".tmp";
        File.WriteAllText(temporaryPath, content, new UTF8Encoding(false));
        File.Move(temporaryPath, path, true);
    }

    public static void UpdateWorkspaceColor(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("Не задан ключ цветового параметра.", nameof(key));
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Не задано значение цвета.", nameof(value));

        object? parsed = ColorConverter.ConvertFromString(value);
        if (parsed is not Color color)
            throw new InvalidDataException($"Не удалось распознать цвет '{value}'.");

        JsonObject root = JsonNode.Parse(File.ReadAllText(WorkspacePalettePath)) as JsonObject
            ?? throw new InvalidDataException("Корень файла палитры должен быть JSON-объектом.");
        JsonObject colors = root["colors"] as JsonObject
            ?? throw new InvalidDataException("В файле палитры отсутствует объект colors.");
        if (!colors.ContainsKey(key))
            throw new KeyNotFoundException($"Параметр '{key}' отсутствует в утверждённой палитре.");

        string updatedReadme = UpdateWorkspaceReadmeValue(key, value);
        colors[key] = value;
        File.WriteAllText(WorkspacePalettePath,
            root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine,
            new UTF8Encoding(false));
        File.WriteAllText(WorkspaceReadmePath, updatedReadme, new UTF8Encoding(false));

        Application.Current.Resources["Workspace." + key] = new SolidColorBrush(color);
        Application.Current.Resources["Workspace." + key + ".Color"] = color;
    }

    private static string UpdateWorkspaceReadmeValue(string key, string value)
    {
        if (!File.Exists(WorkspaceReadmePath))
            throw new FileNotFoundException(
                "Не найден README центральной палитры WORKSPACE_THEME.", WorkspaceReadmePath);

        string[] lines = File.ReadAllLines(WorkspaceReadmePath);
        bool found = false;
        for (int i = 0; i < lines.Length; i++)
        {
            if (!lines[i].StartsWith("|", StringComparison.Ordinal))
                continue;

            string[] columns = lines[i].Split('|');
            if (columns.Length < 7 ||
                !string.Equals(columns[1].Trim(), "`" + key + "`", StringComparison.Ordinal))
                continue;

            columns[2] = " `" + value + "` ";
            lines[i] = string.Join("|", columns);
            found = true;
            break;
        }

        if (!found)
            throw new InvalidDataException(
                $"Для переменной '{key}' не найдена строка документации в WORKSPACE_THEME README.");

        return string.Join(Environment.NewLine, lines) + Environment.NewLine;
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
