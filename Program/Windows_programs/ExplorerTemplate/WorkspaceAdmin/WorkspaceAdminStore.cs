using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace ExplorerTemplate.WorkspaceAdmin;

internal sealed class WorkspaceObjectLayout
{
    public double OffsetX { get; set; }
    public double OffsetY { get; set; }
    public double ScaleX { get; set; } = 1;
    public double ScaleY { get; set; } = 1;
    public bool IsVisible { get; set; } = true;
    public bool IsLocked { get; set; } = true;
}

internal sealed class WorkspaceElementLayout
{
    public double OffsetX { get; set; }
    public double OffsetY { get; set; }
    public double ScaleX { get; set; } = 1;
    public double ScaleY { get; set; } = 1;
    public bool IsVisible { get; set; } = true;
    public bool? IsLocked { get; set; } = true;
}

internal sealed class WorkspaceTextSettings
{
    public string? Text { get; set; }
    public double? FontSize { get; set; }
    public string? FontFamily { get; set; }
    public string? ForegroundPaletteKey { get; set; }
    public string? BackgroundPaletteKey { get; set; }
    public bool? IsVisible { get; set; }
    public double OffsetX { get; set; }
    public double OffsetY { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    public bool? IsLocked { get; set; } = true;
}

internal sealed class WorkspaceCustomGroup
{
    public string Name { get; set; } = "Новая группа";
    public List<string> MemberIds { get; set; } = new();
    public bool IsLocked { get; set; } = true;
}

internal sealed class WorkspaceAdminSettings
{
    public int SchemaVersion { get; set; } = 1;
    public Dictionary<string, WorkspaceObjectLayout> Objects { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, WorkspaceElementLayout> Elements { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, WorkspaceTextSettings> Texts { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, WorkspaceCustomGroup> Groups { get; set; } = new(StringComparer.Ordinal);
}

internal static class WorkspaceAdminStore
{
    private sealed record Snapshot(
        string SettingsJson,
        string WorkspaceColorsJson,
        string WorkspaceReadme);

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static readonly Stack<Snapshot> UndoHistory = new();
    private static readonly Stack<Snapshot> RedoHistory = new();

    private static string SettingsPath =>
        Path.Combine(UpdaterService.DataDirectory, "Settings", "workspace-admin.json");

    public static event EventHandler? HistoryChanged;
    public static bool CanUndo => UndoHistory.Count > 0;
    public static bool CanRedo => RedoHistory.Count > 0;

    public static WorkspaceAdminSettings Load()
    {
        if (!File.Exists(SettingsPath))
            return new WorkspaceAdminSettings();

        try
        {
            return JsonSerializer.Deserialize<WorkspaceAdminSettings>(File.ReadAllText(SettingsPath), Options)
                ?? new WorkspaceAdminSettings();
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Файл настроек объектов рабочей зоны повреждён.", ex);
        }
    }

    public static void Save(WorkspaceAdminSettings settings)
    {
        ExecuteChange(() => WriteSettings(settings));
    }

    public static void ExecuteChange(Action change)
    {
        ArgumentNullException.ThrowIfNull(change);
        Snapshot before = Capture();
        change();
        UndoHistory.Push(before);
        RedoHistory.Clear();
        HistoryChanged?.Invoke(null, EventArgs.Empty);
    }

    public static WorkspaceAdminSettings Undo()
    {
        if (!CanUndo)
            throw new InvalidOperationException("Нет действий для отмены.");

        Snapshot current = Capture();
        Snapshot previous = UndoHistory.Peek();
        Restore(previous);
        UndoHistory.Pop();
        RedoHistory.Push(current);
        HistoryChanged?.Invoke(null, EventArgs.Empty);
        return Load();
    }

    public static WorkspaceAdminSettings Redo()
    {
        if (!CanRedo)
            throw new InvalidOperationException("Нет действий для повтора.");

        Snapshot current = Capture();
        Snapshot next = RedoHistory.Peek();
        Restore(next);
        RedoHistory.Pop();
        UndoHistory.Push(current);
        HistoryChanged?.Invoke(null, EventArgs.Empty);
        return Load();
    }

    private static Snapshot Capture()
    {
        string settingsJson = File.Exists(SettingsPath)
            ? File.ReadAllText(SettingsPath)
            : JsonSerializer.Serialize(new WorkspaceAdminSettings(), Options);
        (string colorsJson, string readme) = ThemeManager.CaptureWorkspacePaletteState();
        return new Snapshot(settingsJson, colorsJson, readme);
    }

    private static void Restore(Snapshot snapshot)
    {
        WriteTextAtomically(SettingsPath, snapshot.SettingsJson);
        ThemeManager.RestoreWorkspacePaletteState(snapshot.WorkspaceColorsJson, snapshot.WorkspaceReadme);
    }

    private static void WriteSettings(WorkspaceAdminSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        WriteTextAtomically(SettingsPath, JsonSerializer.Serialize(settings, Options));
    }

    private static void WriteTextAtomically(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporaryPath = path + ".tmp";
        File.WriteAllText(temporaryPath, content);
        File.Move(temporaryPath, path, true);
    }
}
