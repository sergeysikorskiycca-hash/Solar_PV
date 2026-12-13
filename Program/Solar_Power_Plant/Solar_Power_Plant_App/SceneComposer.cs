using SkiaSharp;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SolarPowerPlant;

internal sealed record SceneLayer(string Id, string RelativePath, string SvgText, string DisplayName, bool Selectable, IReadOnlyList<SKRect> HitBounds, bool IsUserCreated = false, float X = 0, float Y = 0, float Width = 0, float Height = 0, UserObjectDefinition? UserDefinition = null);

internal static class SceneComposer
{
    private static readonly Regex TokenPattern = new(@"\{\{(workspace|style)\.([a-zA-Z0-9_.-]+)\}\}", RegexOptions.Compiled);
    private static readonly object ValuesCacheLock = new();
    private static IReadOnlyDictionary<string, string>? _cachedValues;
    private static string? _cachedWorkspacePalettePath;
    private static string? _cachedStylesPath;
    private static long _cachedWorkspaceWriteTicks;
    private static long _cachedStylesWriteTicks;
    private static long _cachedWorkspaceLength;
    private static long _cachedStylesLength;

    private static readonly IReadOnlyDictionary<string, string> DisplayNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Background"] = "Фон",
        ["House"] = "Дом — потребитель",
        ["Power_Grid"] = "Электросеть",
        ["Inverter"] = "Инвертор",
        ["Solar_Panel_1"] = "Солнечные панели — массив 1",
        ["Solar_Panel_2"] = "Солнечные панели — массив 2",
        ["Battery"] = "Аккумулятор",
        ["Energy_Flow_House"] = "Поток энергии к дому",
        ["Energy_Flow_Grid"] = "Поток энергии от сети",
        ["Energy_Flow_Solar_1"] = "Поток энергии от массива 1",
        ["Energy_Flow_Solar_2"] = "Поток энергии от массива 2",
        ["Energy_Flow_Battery_Red"] = "Красный поток аккумулятора",
        ["Energy_Flow_Battery_Green"] = "Зелёный поток аккумулятора"
    };

    public static List<SceneLayer> BuildLayers(
        string projectRoot,
        string appBaseDirectory,
        Func<MeasurementDefinition, string>? measurementValueResolver = null)
    {
        var manifestPath = Path.Combine(projectRoot, "energy_map_viewer.svg");
        var stylesPath = Path.Combine(projectRoot, "Styles", "styles.json");
        var workspacePalettePath = Path.Combine(appBaseDirectory, "themes", "workspace", "colors.json");

        if (!File.Exists(manifestPath))
            throw new FileNotFoundException("Не найден файл состава энергетической сцены.", manifestPath);
        if (!File.Exists(stylesPath))
            throw new FileNotFoundException("Не найден общий файл стилей.", stylesPath);
        if (!File.Exists(workspacePalettePath))
            throw new FileNotFoundException("Не найдена палитра рабочей сцены.", workspacePalettePath);

        var values = GetSceneValues(workspacePalettePath, stylesPath);

        var normalizedProjectRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectRoot));
        var manifest = XDocument.Load(manifestPath, LoadOptions.PreserveWhitespace);
        var root = manifest.Root ?? throw new InvalidDataException("Файл просмотра не содержит корневой SVG-элемент.");
        var result = new List<SceneLayer>();

        foreach (var layer in root.Descendants().Where(element => element.Attribute("data-object") is not null))
        {
            var relativePath = layer.Attribute("data-object")!.Value.Trim();
            if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
                throw new InvalidDataException("Путь SVG-объекта должен быть относительным путём внутри папки проекта.");

            var objectPath = Path.GetFullPath(Path.Combine(normalizedProjectRoot, relativePath));
            var pathFromProjectRoot = Path.GetRelativePath(normalizedProjectRoot, objectPath);
            if (pathFromProjectRoot == ".." ||
                pathFromProjectRoot.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                Path.IsPathRooted(pathFromProjectRoot))
                throw new InvalidDataException($"Путь SVG-объекта выходит за пределы папки проекта: {relativePath}");
            if (!File.Exists(objectPath))
                throw new FileNotFoundException("Не найден SVG-файл одного из объектов сцены.", objectPath);

            var svgText = ResolveTokens(File.ReadAllText(objectPath), values, relativePath);
            var fileKey = Path.GetFileNameWithoutExtension(objectPath);
            var id = (string?)layer.Attribute("id") ?? fileKey;
            var displayName = DisplayNames.TryGetValue(fileKey, out var knownName) ? knownName : fileKey;
            var hitBoxText = (string?)layer.Attribute("data-hit-box");
            var hitBounds = ParseHitBounds(hitBoxText, id);
            result.Add(new SceneLayer(id, pathFromProjectRoot, svgText, displayName, hitBounds.Count > 0, hitBounds));
        }

        var userObjectService = new UserObjectService(projectRoot, UpdaterService.DataDirectory);
        foreach (var definition in userObjectService.LoadAll())
        {
            var relativePath = Path.Combine("Objects", definition.Id + ".svg").Replace('\\', '/');
            var svgText = ResolveTokens(
                UserObjectService.BuildSvg(definition, measurementValueResolver), values, relativePath);
            var bounds = new[] { new SKRect(definition.X, definition.Y, definition.X + definition.Width, definition.Y + definition.Height) };
            result.Add(new SceneLayer(
                definition.Id, relativePath, svgText, definition.Name, true, bounds,
                true, definition.X, definition.Y, definition.Width, definition.Height, definition));
        }

        if (result.Count == 0)
            throw new InvalidDataException("В манифесте не найдено ни одного SVG-объекта.");
        return result;
    }

    public static string BuildUserObjectSvg(
        UserObjectDefinition definition,
        string projectRoot,
        string appBaseDirectory,
        Func<MeasurementDefinition, string> measurementValueResolver)
    {
        var values = GetSceneValues(
            Path.Combine(appBaseDirectory, "themes", "workspace", "colors.json"),
            Path.Combine(projectRoot, "Styles", "styles.json"));
        var relativePath = Path.Combine("Objects", definition.Id + ".svg").Replace('\\', '/');
        return ResolveTokens(
            UserObjectService.BuildSvg(definition, measurementValueResolver), values, relativePath);
    }

    public static string Build(string projectRoot, string appBaseDirectory)
    {
        var manifestPath = Path.Combine(projectRoot, "energy_map_viewer.svg");
        var manifest = XDocument.Load(manifestPath, LoadOptions.PreserveWhitespace);
        var root = manifest.Root ?? throw new InvalidDataException("Файл просмотра не содержит корневой SVG-элемент.");
        var layers = BuildLayers(projectRoot, appBaseDirectory);
        var byPath = layers.ToDictionary(item => item.RelativePath.Replace('\\', '/'), item => item.SvgText, StringComparer.OrdinalIgnoreCase);

        foreach (var layer in root.Descendants().Where(element => element.Attribute("data-object") is not null).ToList())
        {
            var relativePath = layer.Attribute("data-object")!.Value.Trim().Replace('\\', '/');
            if (!byPath.TryGetValue(relativePath, out var objectSvg))
                throw new InvalidDataException($"Не удалось сопоставить SVG-объект: {relativePath}");
            var fragment = XDocument.Parse(objectSvg, LoadOptions.PreserveWhitespace);
            var fragmentRoot = fragment.Root ?? throw new InvalidDataException($"Пустой SVG-объект: {relativePath}");
            foreach (var node in fragmentRoot.Nodes())
                layer.Add(CloneNode(node));
            layer.Attribute("data-object")!.Remove();
            layer.Attribute("data-hit-box")?.Remove();
        }
        return manifest.ToString(SaveOptions.DisableFormatting);
    }

    private static List<SKRect> ParseHitBounds(string? value, string objectId)
    {
        var result = new List<SKRect>();
        if (string.IsNullOrWhiteSpace(value))
            return result;

        foreach (var box in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = box.Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length != 4 ||
                !float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
                !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) ||
                !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var width) ||
                !float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var height) ||
                width <= 0 || height <= 0)
                throw new InvalidDataException($"Некорректная область выбора SVG-объекта {objectId}: {box}");

            result.Add(new SKRect(x, y, x + width, y + height));
        }
        return result;
    }

    private static string ResolveTokens(string svgText, IReadOnlyDictionary<string, string> values, string relativePath)
    {
        svgText = TokenPattern.Replace(svgText, match =>
        {
            var key = $"{match.Groups[1].Value}.{match.Groups[2].Value}";
            if (!values.TryGetValue(key, out var value))
                throw new InvalidDataException($"Не найдено значение для SVG-переменной {key} в {relativePath}");
            return value;
        });
        if (svgText.Contains("{{", StringComparison.Ordinal))
            throw new InvalidDataException($"В SVG-объекте {relativePath} остались неразрешённые переменные.");
        return svgText;
    }

    private static XNode CloneNode(XNode node) => node switch
    {
        XElement element => new XElement(element),
        XCData cdata => new XCData(cdata.Value),
        XText text => new XText(text.Value),
        XComment comment => new XComment(comment.Value),
        _ => throw new InvalidDataException($"Неподдерживаемый тип SVG-узла: {node.NodeType}")
    };

    private static IReadOnlyDictionary<string, string> GetSceneValues(string workspacePalettePath, string stylesPath)
    {
        var workspacePath = Path.GetFullPath(workspacePalettePath);
        var normalizedStylesPath = Path.GetFullPath(stylesPath);
        var workspaceInfo = new FileInfo(workspacePath);
        var stylesInfo = new FileInfo(normalizedStylesPath);
        if (!workspaceInfo.Exists || !stylesInfo.Exists)
            throw new FileNotFoundException("Не найдена палитра рабочей сцены или общий файл стилей.");

        var workspaceTicks = workspaceInfo.LastWriteTimeUtc.Ticks;
        var stylesTicks = stylesInfo.LastWriteTimeUtc.Ticks;
        lock (ValuesCacheLock)
        {
            if (_cachedValues is not null
                && string.Equals(_cachedWorkspacePalettePath, workspacePath, StringComparison.OrdinalIgnoreCase)
                && string.Equals(_cachedStylesPath, normalizedStylesPath, StringComparison.OrdinalIgnoreCase)
                && _cachedWorkspaceWriteTicks == workspaceTicks
                && _cachedStylesWriteTicks == stylesTicks
                && _cachedWorkspaceLength == workspaceInfo.Length
                && _cachedStylesLength == stylesInfo.Length)
                return _cachedValues;

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            ReadJsonValues(workspacePath, "workspace", values);
            ReadJsonValues(normalizedStylesPath, "style", values);
            _cachedWorkspacePalettePath = workspacePath;
            _cachedStylesPath = normalizedStylesPath;
            _cachedWorkspaceWriteTicks = workspaceTicks;
            _cachedStylesWriteTicks = stylesTicks;
            _cachedWorkspaceLength = workspaceInfo.Length;
            _cachedStylesLength = stylesInfo.Length;
            _cachedValues = values;
            return values;
        }
    }

    private static void ReadJsonValues(string path, string prefix, IDictionary<string, string> values)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        Flatten(document.RootElement, prefix, values);
    }

    private static void Flatten(JsonElement element, string prefix, IDictionary<string, string> values)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
                Flatten(property.Value, $"{prefix}.{property.Name}", values);
            return;
        }

        if (element.ValueKind is JsonValueKind.String or JsonValueKind.Number)
        {
            values[prefix] = element.ValueKind == JsonValueKind.String
                ? element.GetString() ?? string.Empty
                : element.GetRawText();
            return;
        }

        throw new InvalidDataException($"Неподдерживаемое значение в JSON: {prefix}");
    }
}
