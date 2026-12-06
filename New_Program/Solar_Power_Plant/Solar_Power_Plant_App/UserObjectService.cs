using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text.Json;
using SolarPowerPlant.Connections.Core;

namespace SolarPowerPlant;

internal sealed class MeasurementDefinition
{
    public string Value { get; set; } = "0";
    public string Unit { get; set; } = "";
    public string SourceKey { get; set; } = "manual";
}

internal sealed record MeasurementSourceOption(string Key, string DisplayName, bool IsManual);

internal static class MeasurementSourceCatalog
{
    public const string Manual = "manual";
    public const string RtcTime = "rtc.time";
    public const string RtcDate = "rtc.date";

    public static IReadOnlyList<MeasurementSourceOption> Sources { get; } =
    [
        new(Manual, "Ручное значение", true),
        new(RtcTime, "Время DS3231", false),
        new(RtcDate, "Дата DS3231", false)
    ];

    public static bool IsManual(string? sourceKey) => sourceKey == Manual;

    public static string ResolveDisplayValue(MeasurementDefinition measurement)
    {
        if (measurement.SourceKey == RtcTime || measurement.SourceKey == RtcDate)
        {
            if (!ConnectionStatus.TryGetDeviceTime(out var rtcTime, out var qualityValid))
                return "—";

            var value = measurement.SourceKey == RtcTime
                ? rtcTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
                : rtcTime.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
            return value + (qualityValid ? string.Empty : "*");
        }

        return measurement.Value ?? string.Empty;
    }
}

internal sealed class UserObjectDefinition
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "Voltmeter";
    public string Name { get; set; } = "Новый объект";
    public string Text { get; set; } = "Текст";
    // Value и Unit оставлены для совместимости со старыми файлами объектов.
    // Они всегда синхронизируются с первой строкой Measurements.
    public string Value { get; set; } = "0";
    public string Unit { get; set; } = "";
    public List<MeasurementDefinition> Measurements { get; set; } = new();
    public float X { get; set; } = 100;
    public float Y { get; set; } = 100;
    public float Width { get; set; } = 220;
    public float Height { get; set; } = 90;
    public string ColorTheme { get; set; } = "blue";
    public string Shape { get; set; } = "auto";
    public string BackgroundMode { get; set; } = "theme";
    public float TextFontSize { get; set; } = 16;
    public float ValueFontSize { get; set; } = 24;
    public float UnitFontSize { get; set; } = 16;
    public float LineSpacingPercent { get; set; } = 100;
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
    private static readonly HashSet<string> AllowedMeasurementSources = new(StringComparer.Ordinal)
        { MeasurementSourceCatalog.Manual, MeasurementSourceCatalog.RtcTime, MeasurementSourceCatalog.RtcDate };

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

            // Обратная совместимость со старым типом Indicator.
            var migrateLegacyIndicator = string.Equals(definition.Type, "Indicator", StringComparison.Ordinal);
            if (migrateLegacyIndicator)
                definition.Type = "Voltmeter";

            // Старые JSON содержат только Value и Unit. Переносим их в первую
            // строку, не меняя существующее показание и единицу измерения.
            var migrateMeasurements = definition.Measurements is null || definition.Measurements.Count == 0;
            EnsureMeasurements(definition);
            Validate(definition);

            var svgPath = GetSvgPath(definition.Id);
            if (migrateLegacyIndicator || migrateMeasurements)
            {
                Save(definition);
            }
            else if (!File.Exists(svgPath))
            {
                throw new FileNotFoundException($"Не найден SVG пользовательского объекта {definition.Name}.", svgPath);
            }
            result.Add(definition);
        }
        return result.OrderBy(item => item.ZIndex).ToArray();
    }

    public UserObjectDefinition CreateDefault()
    {
        var id = "User_" + Guid.NewGuid().ToString("N");
        return new UserObjectDefinition
        {
            Id = id,
            Type = "Voltmeter",
            Name = "Новый вольтметр",
            Text = "Напряжение",
            Value = "0",
            Unit = "В",
            Measurements = new List<MeasurementDefinition>
            {
                new() { Value = "0", Unit = "", SourceKey = MeasurementSourceCatalog.RtcTime }
            },
            X = 100,
            Y = 100
        };
    }

    public void Save(UserObjectDefinition definition)
    {
        definition.Name = definition.Name?.Trim() ?? "";
        EnsureMeasurements(definition);
        var requiredHeight = GetRequiredHeight(
            definition.Measurements.Count, definition.ValueFontSize, definition.UnitFontSize, definition.LineSpacingPercent);
        if (definition.Height < requiredHeight)
        {
            if (requiredHeight > 500 || definition.Y + requiredHeight > 905)
                throw new InvalidDataException("Для выбранного количества строк не хватает высоты в текущем положении объекта.");
            definition.Height = requiredHeight;
        }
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

    internal static float GetRequiredHeight(int measurementCount, float valueFontSize, float unitFontSize, float lineSpacingPercent)
    {
        var largestFontSize = Math.Max(valueFontSize, unitFontSize);
        var lineHeight = Math.Max(largestFontSize * 1.15f, largestFontSize * 1.25f * lineSpacingPercent / 100f);
        return 44f + measurementCount * lineHeight;
    }

    internal static void EnsureMeasurements(UserObjectDefinition item)
    {
        item.Text ??= "";
        item.Value ??= "";
        item.Unit ??= "";
        item.Measurements ??= new List<MeasurementDefinition>();
        if (item.Measurements.Count == 0)
            item.Measurements.Add(new MeasurementDefinition
            {
                Value = item.Value,
                Unit = item.Unit,
                SourceKey = MeasurementSourceCatalog.Manual
            });

        if (item.Measurements.Count > 0 && item.Measurements[0] is not null)
        {
            item.Measurements[0].Value ??= "";
            item.Measurements[0].Unit ??= "";
            item.Measurements[0].SourceKey ??= MeasurementSourceCatalog.Manual;
            item.Value = item.Measurements[0].Value;
            item.Unit = item.Measurements[0].Unit;
        }
    }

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
        if (!string.Equals(item.Type, "Voltmeter", StringComparison.Ordinal))
            throw new InvalidDataException("Поддерживается только вольтметр.");
        if (!AllowedThemes.Contains(item.ColorTheme))
            throw new InvalidDataException("Неизвестная цветовая схема пользовательского объекта.");
        if (!AllowedShapes.Contains(item.Shape))
            throw new InvalidDataException("Неизвестная форма пользовательского объекта.");
        if (!AllowedBackgroundModes.Contains(item.BackgroundMode))
            throw new InvalidDataException("Неизвестный вариант фона пользовательского объекта.");
        if (string.IsNullOrWhiteSpace(item.Name) || item.Name.Trim().Length > 80)
            throw new InvalidDataException("Название объекта должно содержать от 1 до 80 символов.");
        if (!float.IsFinite(item.TextFontSize) || !float.IsFinite(item.ValueFontSize) || !float.IsFinite(item.UnitFontSize) ||
            item.TextFontSize < 8 || item.TextFontSize > 72 || item.ValueFontSize < 8 || item.ValueFontSize > 96 || item.UnitFontSize < 8 || item.UnitFontSize > 72)
            throw new InvalidDataException("Размер шрифта должен быть от 8 до 72 пунктов для надписи и единицы измерения, и от 8 до 96 пунктов для показаний.");
        if (!float.IsFinite(item.LineSpacingPercent) || item.LineSpacingPercent < 50 || item.LineSpacingPercent > 150)
            throw new InvalidDataException("Межстрочное расстояние должно быть от 50 до 150 процентов.");
        if (item.Text.Length > 240)
            throw new InvalidDataException("Надпись на объекте слишком длинная.");
        if (item.Measurements is null || item.Measurements.Count is < 1 or > 5)
            throw new InvalidDataException("Количество измеряемых значений должно быть от 1 до 5.");
        foreach (var measurement in item.Measurements)
        {
            if (measurement is null)
                throw new InvalidDataException("Строка измерения не может быть пустой.");
            measurement.Value ??= "";
            measurement.Unit ??= "";
            measurement.SourceKey ??= MeasurementSourceCatalog.Manual;
            if (!AllowedMeasurementSources.Contains(measurement.SourceKey))
                throw new InvalidDataException("Выбран неизвестный источник измеряемого значения.");
            if (measurement.Value.Length > 40 || measurement.Unit.Length > 16)
                throw new InvalidDataException("Значение не должно превышать 40 символов, единица измерения — 16 символов.");
        }
        if (!float.IsFinite(item.X) || !float.IsFinite(item.Y) ||
            !float.IsFinite(item.Width) || !float.IsFinite(item.Height) ||
            item.Width < 40 || item.Height < 32 || item.Width > 900 || item.Height > 500 ||
            item.X < 0 || item.Y < 0 || item.X + item.Width > 1409 || item.Y + item.Height > 905)
            throw new InvalidDataException("Объект должен находиться внутри сцены; минимальный размер — 40 × 32.");
    }

    private static string FormatSvgNumber(float value) =>
        value.ToString("0.##", CultureInfo.InvariantCulture);

    internal static string BuildSvg(
        UserObjectDefinition item,
        Func<MeasurementDefinition, string>? valueResolver = null)
    {
        var width = FormatSvgNumber(item.Width);
        var height = FormatSvgNumber(item.Height);
        var panelWidth = FormatSvgNumber(item.Width - 2);
        var panelHeight = FormatSvgNumber(item.Height - 2);
        var text = SecurityElement.Escape(item.Text ?? "") ?? "";
        var theme = item.ColorTheme;
        var background = $"{{{{workspace.user_objects.{theme}.background}}}}";
        var outline = $"{{{{workspace.user_objects.{theme}.outline}}}}";
        var panelFill = item.BackgroundMode == "transparent" ? "none" : background;
        var panelStroke = item.BackgroundMode == "transparent" ? "none" : outline;
        var foreground = $"{{{{workspace.user_objects.{theme}.text}}}}";
        var accent = $"{{{{workspace.user_objects.{theme}.accent}}}}";
        var border = "{{style.user-objects.border-width}}";
        var radius = "{{style.user-objects.corner-radius}}";

        var panelShape = item.Shape switch
        {
            "rectangle" => $@"<rect x=""1"" y=""1"" width=""{panelWidth}"" height=""{panelHeight}"" rx=""0"" fill=""{panelFill}"" stroke=""{panelStroke}"" stroke-width=""{border}""/>",
            "circle" => $@"<ellipse cx=""{FormatSvgNumber(item.Width / 2)}"" cy=""{FormatSvgNumber(item.Height / 2)}"" rx=""{FormatSvgNumber(item.Width / 2 - 1)}"" ry=""{FormatSvgNumber(item.Height / 2 - 1)}"" fill=""{panelFill}"" stroke=""{panelStroke}"" stroke-width=""{border}""/>",
            _ => $@"<rect x=""1"" y=""1"" width=""{panelWidth}"" height=""{panelHeight}"" rx=""{radius}"" fill=""{panelFill}"" stroke=""{panelStroke}"" stroke-width=""{border}""/>"
        };

        var textFontSize = FormatSvgNumber(item.TextFontSize);
        var valueFontSize = FormatSvgNumber(item.ValueFontSize);
        var unitFontSize = FormatSvgNumber(item.UnitFontSize);
        var caption = string.IsNullOrWhiteSpace(text)
            ? ""
            : $@"<text x=""12"" y=""24"" fill=""{accent}"" font-family=""Segoe UI"" font-size=""{textFontSize}"" font-weight=""700"">{text}</text>";

        var largestRowFontSize = Math.Max(item.ValueFontSize, item.UnitFontSize);
        var lineHeight = Math.Max(largestRowFontSize * 1.15f, largestRowFontSize * 1.25f * item.LineSpacingPercent / 100f);
        var availableHeight = item.Height - 44f;
        var totalRowsHeight = lineHeight * item.Measurements.Count;
        var firstRowTop = 34f + Math.Max(0f, (availableHeight - totalRowsHeight) / 2f);
        var body = new System.Text.StringBuilder();
        body.Append(panelShape);
        body.Append(caption);

        for (var index = 0; index < item.Measurements.Count; index++)
        {
            var measurement = item.Measurements[index];
            var resolvedValue = valueResolver?.Invoke(measurement)
                ?? (measurement.SourceKey == MeasurementSourceCatalog.Manual ? measurement.Value : "—");
            var value = SecurityElement.Escape(resolvedValue ?? "") ?? "";
            var unit = SecurityElement.Escape(
                measurement.SourceKey == MeasurementSourceCatalog.Manual ? measurement.Unit ?? "" : "") ?? "";
            var readingY = FormatSvgNumber(firstRowTop + lineHeight * (index + 0.72f));
            var unitX = FormatSvgNumber(item.Width - 12);
            body.Append($@"<text x=""12"" y=""{readingY}"" fill=""{foreground}"" font-family=""Segoe UI"" font-size=""{valueFontSize}"" font-weight=""700"">{value}</text>");
            body.Append($@"<text x=""{unitX}"" y=""{readingY}"" text-anchor=""end"" fill=""{accent}"" font-family=""Segoe UI"" font-size=""{unitFontSize}"">{unit}</text>");
        }

        return $@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""{width}"" height=""{height}"" viewBox=""0 0 {width} {height}"">{body}</svg>";
    }
}
