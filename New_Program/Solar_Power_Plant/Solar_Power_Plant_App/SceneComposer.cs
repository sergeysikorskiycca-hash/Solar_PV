using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SolarPowerPlant;

internal static class SceneComposer
{
    private static readonly Regex TokenPattern = new(@"\{\{(workspace|style)\.([a-zA-Z0-9_.-]+)\}\}", RegexOptions.Compiled);

    public static string Build(string projectRoot, string appBaseDirectory)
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

        var manifest = XDocument.Load(manifestPath, LoadOptions.PreserveWhitespace);
        var root = manifest.Root ?? throw new InvalidDataException("Файл просмотра не содержит корневой SVG-элемент.");

        foreach (var layer in root.Descendants().Where(element => element.Attribute("data-object") is not null).ToList())
        {
            var relativePath = layer.Attribute("data-object")!.Value.Trim();
            if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
                throw new InvalidDataException("Путь SVG-объекта должен быть относительным путём внутри папки проекта.");

            var normalizedProjectRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectRoot));
            var objectPath = Path.GetFullPath(Path.Combine(normalizedProjectRoot, relativePath));
            var pathFromProjectRoot = Path.GetRelativePath(normalizedProjectRoot, objectPath);

            // Проверяем относительный путь, а не StartsWith(root + separator):
            // последний вариант ошибочно отклоняет корректные пути, если root уже оканчивается разделителем.
            if (pathFromProjectRoot == ".." ||
                pathFromProjectRoot.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                Path.IsPathRooted(pathFromProjectRoot))
                throw new InvalidDataException($"Путь SVG-объекта выходит за пределы папки проекта: {relativePath}");

            relativePath = pathFromProjectRoot;

            if (!File.Exists(objectPath))
                throw new FileNotFoundException("Не найден SVG-файл одного из объектов сцены.", objectPath);

            var fragment = XDocument.Load(objectPath, LoadOptions.PreserveWhitespace);
            var fragmentRoot = fragment.Root ?? throw new InvalidDataException($"Пустой SVG-объект: {relativePath}");

            foreach (var node in fragmentRoot.Nodes())
                layer.Add(CloneNode(node));

            layer.Attribute("data-object")!.Remove();
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        ReadJsonValues(workspacePalettePath, "workspace", values);
        ReadJsonValues(stylesPath, "style", values);

        var svgText = manifest.ToString(SaveOptions.DisableFormatting);
        svgText = TokenPattern.Replace(svgText, match =>
        {
            var key = $"{match.Groups[1].Value}.{match.Groups[2].Value}";
            if (!values.TryGetValue(key, out var value))
                throw new InvalidDataException($"Не найдено значение для SVG-переменной: {key}");

            return value;
        });

        if (svgText.Contains("{{", StringComparison.Ordinal))
            throw new InvalidDataException("В собранной SVG-сцене остались неразрешённые переменные.");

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