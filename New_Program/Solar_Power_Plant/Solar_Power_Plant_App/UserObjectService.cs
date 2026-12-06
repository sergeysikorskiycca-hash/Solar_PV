using System.Globalization;
using System.IO;
using System.Security;
using System.Text.Json;

namespace SolarPowerPlant;

internal sealed class UserObjectDefinition
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "Indicator";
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
        return new UserObjectDefinition { Id = id, Type = "Indicator", Name = "Новый индикатор", Text = "Параметр", X = 100, Y = 100 };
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
        if (!string.Equals(item.Type, "Indicator", StringComparison.Ordinal))
            throw new InvalidDataException("Поддерживается только универсальный индикатор.");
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
        var text = SecurityElement.Escape(System.Text.RegularExpressions.Regex.Replace(item.Text ?? "", @"\s+", " ").Trim()) ?? "";
        var value = SecurityElement.Escape(System.Text.RegularExpressions.Regex.Replace(item.Value ?? "", @"\s+", " ").Trim()) ?? "";
        var unit = SecurityElement.Escape(System.Text.RegularExpressions.Regex.Replace(item.Unit ?? "", @"\s+", " ").Trim()) ?? "";
        var theme = item.ColorTheme;
        var background = $"{{{{workspace.user_objects.{theme}.background}}}}";
        var panelFill = item.BackgroundMode == "transparent" ? "none" : background;
        var outline = $"{{{{workspace.user_objects.{theme}.outline}}}}";
        var foreground = $"{{{{workspace.user_objects.{theme}.text}}}}";
        var accent = $"{{{{workspace.user_objects.{theme}.accent}}}}";
        var border = "{{style.user-objects.border-width}}";
        var radius = "{{style.user-objects.corner-radius}}";

        var panelShape = item.Shape switch
        {
            "rectangle" => $@"<rect x=""1"" y=""1"" width=""{item.Width - 2:0.##}"" height=""{item.Height - 2:0.##}"" rx=""0"" fill=""{panelFill}"" stroke=""{outline}"" stroke-width=""{border}""/>",
            "circle" => $@"<ellipse cx=""{item.Width / 2:0.##}"" cy=""{item.Height / 2:0.##}"" rx=""{item.Width / 2 - 1:0.##}"" ry=""{item.Height / 2 - 1:0.##}"" fill=""{panelFill}"" stroke=""{outline}"" stroke-width=""{border}""/>",
            _ => $@"<rect x=""1"" y=""1"" width=""{item.Width - 2:0.##}"" height=""{item.Height - 2:0.##}"" rx=""{radius}"" fill=""{panelFill}"" stroke=""{outline}"" stroke-width=""{border}""/>"
        };

        // Компоновка по образцу эталонного SVG:
        // название — одна строка по центру; значение и единица — отдельные
        // текстовые элементы на общей второй строке.
        var lampRadius = Math.Min(item.Height * 0.13f, item.Width * 0.055f);
        var lampX = Math.Max(lampRadius + 5f, item.Width * 0.09f);
        var lampY = item.Height * 0.5f;

        // Текст центрируется относительно всей панели, а не области справа от лампы.
        var horizontalPadding = Math.Max(8f, item.Width * 0.06f);
        var availableTextWidth = Math.Max(12f, item.Width - horizontalPadding * 2f);
        var labelFont = Math.Min(item.TextFontSize, Math.Max(8f, item.Height * 0.24f));
        if (text.Length > 0)
            labelFont = Math.Min(labelFont, Math.Max(8f, availableTextWidth / (text.Length * 0.62f)));

        var valueFont = Math.Min(item.ValueFontSize, Math.Max(8f, item.Height * 0.34f));
        var unitFont = Math.Min(item.TextFontSize, Math.Max(8f, item.Height * 0.22f));
        var valueWidth = value.Length * valueFont * 0.62f;
        var unitWidth = unit.Length * unitFont * 0.58f;
        var valueUnitGap = unit.Length > 0 && value.Length > 0 ? Math.Max(4f, item.Width * 0.02f) : 0f;

        // Уменьшаем шрифты пропорционально, если вторая строка не помещается.
        var secondLineWidth = valueWidth + valueUnitGap + unitWidth;
        var secondLineScale = secondLineWidth > availableTextWidth
            ? availableTextWidth / secondLineWidth
            : 1f;
        valueFont *= secondLineScale;
        unitFont *= secondLineScale;
        valueWidth *= secondLineScale;
        unitWidth *= secondLineScale;
        valueUnitGap *= secondLineScale;

        var centerX = item.Width / 2f;
        var labelY = item.Height * 0.37f;
        var valueY = item.Height * 0.72f;
        // Значение выравнивается по правому краю, единица — по левому.
        // Их общая группа при этом остаётся строго по центру панели.
        var valueX = centerX + (valueWidth - unitWidth - valueUnitGap) / 2f;
        var unitX = valueX + valueUnitGap;

        var labelFontText = labelFont.ToString("0.##", CultureInfo.InvariantCulture);
        var valueFontText = valueFont.ToString("0.##", CultureInfo.InvariantCulture);
        var unitFontText = unitFont.ToString("0.##", CultureInfo.InvariantCulture);

        var body = $@"{panelShape}
            <circle cx=""{lampX:0.##}"" cy=""{lampY:0.##}"" r=""{lampRadius:0.##}"" fill=""{accent}"" stroke=""{outline}"" stroke-width=""{border}""/>
            <text x=""{centerX:0.##}"" y=""{labelY:0.##}"" text-anchor=""middle"" fill=""{foreground}"" font-family=""Segoe UI"" font-size=""{labelFontText}"" font-weight=""600"">{text}</text>
            <text x=""{valueX:0.##}"" y=""{valueY:0.##}"" text-anchor=""end"" fill=""{foreground}"" font-family=""Segoe UI"" font-size=""{valueFontText}"" font-weight=""700"">{value}</text>
            <text x=""{unitX:0.##}"" y=""{valueY:0.##}"" text-anchor=""start"" fill=""{accent}"" font-family=""Segoe UI"" font-size=""{unitFontText}"">{unit}</text>";
        return $@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""{width}"" height=""{height}"" viewBox=""0 0 {width} {height}"">{body}</svg>";
    }
}
