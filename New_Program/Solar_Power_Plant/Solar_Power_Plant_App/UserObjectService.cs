using System.Globalization;
using System.IO;
using System.Security;
using System.Text.Json;

namespace SolarPowerPlant;

internal sealed class UserObjectDefinition
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "Text";
    public string Name { get; set; } = "Новый объект";
    public string Text { get; set; } = "Текст";
    public string Value { get; set; } = "0";
    public string Unit { get; set; } = "";
    public float X { get; set; } = 100;
    public float Y { get; set; } = 100;
    public float Width { get; set; } = 220;
    public float Height { get; set; } = 90;
    public string ColorTheme { get; set; } = "blue";
    public string Shape { get; set; } = "auto";
    public string BackgroundMode { get; set; } = "theme";
    public float TextFontSize { get; set; } = 16;
    public float ValueFontSize { get; set; } = 24;
    public int ZIndex { get; set; }
}

internal sealed class UserObjectService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly HashSet<string> AllowedTypes = new(StringComparer.Ordinal)
        { "Text", "Button", "Info", "Voltmeter", "Ammeter", "Wattmeter", "Indicator" };
    private static readonly HashSet<string> AllowedThemes = new(StringComparer.Ordinal)
        { "blue", "green", "orange", "red", "light" };
    private static readonly HashSet<string> AllowedShapes = new(StringComparer.Ordinal)
        { "auto", "rectangle", "rounded", "circle" };
    private static readonly HashSet<string> AllowedBackgroundModes = new(StringComparer.Ordinal)
        { "theme", "transparent" };

    private readonly string _objectsRoot;
    private readonly string _metadataRoot;

    public UserObjectService(string projectRoot, string dataRoot)
    {
        var normalizedRoot = Path.GetFullPath(projectRoot);
        _objectsRoot = Path.GetFullPath(Path.Combine(normalizedRoot, "Objects"));
        _metadataRoot = Path.GetFullPath(Path.Combine(dataRoot, "UserObjects"));
        Directory.CreateDirectory(_objectsRoot);
        Directory.CreateDirectory(_metadataRoot);
    }

    public IReadOnlyList<UserObjectDefinition> LoadAll()
    {
        var result = new List<UserObjectDefinition>();
        foreach (var metadataPath in Directory.EnumerateFiles(_metadataRoot, "User_*.json").OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            var definition = JsonSerializer.Deserialize<UserObjectDefinition>(File.ReadAllText(metadataPath))
                ?? throw new InvalidDataException($"Повреждены настройки пользовательского объекта: {Path.GetFileName(metadataPath)}");
            if (!string.Equals(Path.GetFileNameWithoutExtension(metadataPath), definition.Id, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Имя файла настроек не совпадает с ID объекта: {Path.GetFileName(metadataPath)}");
            Validate(definition);
            if (!File.Exists(GetSvgPath(definition.Id)))
                throw new FileNotFoundException($"Не найден SVG пользовательского объекта {definition.Name}.", GetSvgPath(definition.Id));
            result.Add(definition);
        }
        return result.OrderBy(item => item.ZIndex).ToArray();
    }

    public UserObjectDefinition CreateDefault()
    {
        var id = "User_" + Guid.NewGuid().ToString("N");
        return new UserObjectDefinition { Id = id, Name = "Новый объект", Text = "Текст", X = 100, Y = 100 };
    }

    public void Save(UserObjectDefinition definition)
    {
        definition.Name = definition.Name?.Trim() ?? "";
        definition.Text ??= "";
        definition.Value ??= "";
        definition.Unit ??= "";
        Validate(definition);
        var svgPath = GetSvgPath(definition.Id);
        var metadataPath = GetMetadataPath(definition.Id);
        var svgTemp = svgPath + ".tmp";
        var metadataTemp = metadataPath + ".tmp";
        File.WriteAllText(svgTemp, BuildSvg(definition), new System.Text.UTF8Encoding(false));
        File.WriteAllText(metadataTemp, JsonSerializer.Serialize(definition, JsonOptions), new System.Text.UTF8Encoding(false));
        File.Move(svgTemp, svgPath, true);
        File.Move(metadataTemp, metadataPath, true);
    }

    public void DeletePermanently(string id)
    {
        ValidateId(id);
        var svgPath = GetSvgPath(id);
        var metadataPath = GetMetadataPath(id);
        if (File.Exists(metadataPath))
            File.Delete(metadataPath);
        if (File.Exists(svgPath))
            File.Delete(svgPath);
    }

    public string GetSvgPath(string id)
    {
        ValidateId(id);
        return Path.Combine(_objectsRoot, id + ".svg");
    }

    public bool HasMetadata(string id) => File.Exists(GetMetadataPath(id));

    private string GetMetadataPath(string id)
    {
        ValidateId(id);
        return Path.Combine(_metadataRoot, id + ".json");
    }

    private static void ValidateId(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || !System.Text.RegularExpressions.Regex.IsMatch(id, @"^User_[0-9a-f]{32}$"))
            throw new InvalidDataException("Недопустимый идентификатор пользовательского объекта.");
    }

    private static void Validate(UserObjectDefinition item)
    {
        ValidateId(item.Id);
        if (!AllowedTypes.Contains(item.Type))
            throw new InvalidDataException("Неизвестный тип пользовательского объекта.");
        if (!AllowedThemes.Contains(item.ColorTheme))
            throw new InvalidDataException("Неизвестная цветовая схема пользовательского объекта.");
        if (!AllowedShapes.Contains(item.Shape))
            throw new InvalidDataException("Неизвестная форма пользовательского объекта.");
        if (!AllowedBackgroundModes.Contains(item.BackgroundMode))
            throw new InvalidDataException("Неизвестный вариант фона пользовательского объекта.");
        if (string.IsNullOrWhiteSpace(item.Name) || item.Name.Trim().Length > 80)
            throw new InvalidDataException("Название объекта должно содержать от 1 до 80 символов.");
        if (!float.IsFinite(item.TextFontSize) || !float.IsFinite(item.ValueFontSize) ||
            item.TextFontSize < 8 || item.TextFontSize > 72 || item.ValueFontSize < 8 || item.ValueFontSize > 96)
            throw new InvalidDataException("Размер шрифта должен быть от 8 до 72 пунктов для текста и от 8 до 96 пунктов для показаний.");
        if (item.Text.Length > 240 || item.Value.Length > 40 || item.Unit.Length > 16)
            throw new InvalidDataException("Текст, значение или единица измерения слишком длинные.");
        if (!float.IsFinite(item.X) || !float.IsFinite(item.Y) ||
            !float.IsFinite(item.Width) || !float.IsFinite(item.Height) ||
            item.Width < 40 || item.Height < 32 || item.Width > 900 || item.Height > 500 ||
            item.X < 0 || item.Y < 0 || item.X + item.Width > 1409 || item.Y + item.Height > 905)
            throw new InvalidDataException("Объект должен находиться внутри сцены; минимальный размер — 40 × 32.");
    }

    private static string BuildSvg(UserObjectDefinition item)
    {
        var width = item.Width.ToString("0.##", CultureInfo.InvariantCulture);
        var height = item.Height.ToString("0.##", CultureInfo.InvariantCulture);
        var textFontSize = item.TextFontSize.ToString("0.##", CultureInfo.InvariantCulture);
        var valueFontSize = item.ValueFontSize.ToString("0.##", CultureInfo.InvariantCulture);
        var title = SecurityElement.Escape(item.Name) ?? "";
        var text = SecurityElement.Escape(item.Text) ?? "";
        var value = SecurityElement.Escape(item.Value) ?? "";
        var unit = SecurityElement.Escape(item.Unit) ?? "";
        var theme = item.ColorTheme;
        var background = $"{{{{workspace.user_objects.{theme}.background}}}}";
        var panelFill = item.BackgroundMode == "transparent" ? "none" : background;
        var outline = $"{{{{workspace.user_objects.{theme}.outline}}}}";
        var foreground = $"{{{{workspace.user_objects.{theme}.text}}}}";
        var accent = $"{{{{workspace.user_objects.{theme}.accent}}}}";
        var meterCaption = string.IsNullOrWhiteSpace(text)
            ? ""
            : $@"<text x=""12"" y=""24"" fill=""{accent}"" font-family=""Segoe UI"" font-size=""{textFontSize}"" font-weight=""700"">{text}</text>";
        var border = "{{style.user-objects.border-width}}";
        var radius = "{{style.user-objects.corner-radius}}";
        var panelShape = item.Shape switch
        {
            "rectangle" => $@"<rect x=""1"" y=""1"" width=""{item.Width - 2:0.##}"" height=""{item.Height - 2:0.##}"" rx=""0"" fill=""{panelFill}"" stroke=""{outline}"" stroke-width=""{border}""/>",
            "circle" => $@"<ellipse cx=""{item.Width / 2:0.##}"" cy=""{item.Height / 2:0.##}"" rx=""{item.Width / 2 - 1:0.##}"" ry=""{item.Height / 2 - 1:0.##}"" fill=""{panelFill}"" stroke=""{outline}"" stroke-width=""{border}""/>",
            _ => $@"<rect x=""1"" y=""1"" width=""{item.Width - 2:0.##}"" height=""{item.Height - 2:0.##}"" rx=""{radius}"" fill=""{panelFill}"" stroke=""{outline}"" stroke-width=""{border}""/>"
        };
        var buttonShape = item.Shape switch
        {
            "rectangle" => $@"<rect x=""1"" y=""1"" width=""{item.Width - 2:0.##}"" height=""{item.Height - 2:0.##}"" rx=""0"" fill=""{panelFill}"" stroke=""{outline}"" stroke-width=""{border}""/>",
            "circle" => $@"<ellipse cx=""{item.Width / 2:0.##}"" cy=""{item.Height / 2:0.##}"" rx=""{item.Width / 2 - 1:0.##}"" ry=""{item.Height / 2 - 1:0.##}"" fill=""{panelFill}"" stroke=""{outline}"" stroke-width=""{border}""/>",
            "rounded" => $@"<rect x=""1"" y=""1"" width=""{item.Width - 2:0.##}"" height=""{item.Height - 2:0.##}"" rx=""{radius}"" fill=""{panelFill}"" stroke=""{outline}"" stroke-width=""{border}""/>",
            _ => $@"<rect x=""1"" y=""1"" width=""{item.Width - 2:0.##}"" height=""{item.Height - 2:0.##}"" rx=""{{{{style.user-objects.button-radius}}}}"" fill=""{panelFill}"" stroke=""{outline}"" stroke-width=""{border}""/>"
        };
        var textShape = item.Shape == "auto" ? "" : panelShape;
        var body = item.Type switch
        {
            "Text" => $@"{textShape}<text x=""6"" y=""{item.Height * 0.62f:0.##}"" fill=""{foreground}"" font-family=""Segoe UI"" font-size=""{textFontSize}"" font-weight=""600"">{text}</text>",
            "Button" => $@"{buttonShape}<text x=""50%"" y=""50%"" text-anchor=""middle"" dominant-baseline=""middle"" fill=""{foreground}"" font-family=""Segoe UI"" font-size=""{{{{style.user-objects.title-size}}}}"" font-weight=""600"">{text}</text>",
            "Info" => $@"{panelShape}<text x=""12"" y=""25"" fill=""{accent}"" font-family=""Segoe UI"" font-size=""{{{{style.user-objects.title-size}}}}"" font-weight=""700"">{title}</text><text x=""12"" y=""{item.Height * 0.68f:0.##}"" fill=""{foreground}"" font-family=""Segoe UI"" font-size=""{{{{style.user-objects.value-size}}}}"">{text}</text>",
            "Voltmeter" or "Ammeter" or "Wattmeter" => $@"{panelShape}{meterCaption}<text x=""12"" y=""{item.Height * 0.70f:0.##}"" fill=""{foreground}"" font-family=""Segoe UI"" font-size=""{valueFontSize}"" font-weight=""700"">{value}</text><text x=""{item.Width - 12:0.##}"" y=""{item.Height * 0.70f:0.##}"" text-anchor=""end"" fill=""{accent}"" font-family=""Segoe UI"" font-size=""{textFontSize}"">{unit}</text>",
            "Indicator" => $@"<circle cx=""{item.Height * 0.42f:0.##}"" cy=""{item.Height * 0.5f:0.##}"" r=""{item.Height * 0.25f:0.##}"" fill=""{accent}"" stroke=""{outline}"" stroke-width=""{border}""/><text x=""{item.Height * 0.85f:0.##}"" y=""{item.Height * 0.58f:0.##}"" fill=""{foreground}"" font-family=""Segoe UI"" font-size=""{{{{style.user-objects.title-size}}}}"">{text}</text>",
            _ => throw new InvalidDataException("Неподдерживаемый тип объекта.")
        };
        return $@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""{width}"" height=""{height}"" viewBox=""0 0 {width} {height}"">{body}</svg>";
    }
}
