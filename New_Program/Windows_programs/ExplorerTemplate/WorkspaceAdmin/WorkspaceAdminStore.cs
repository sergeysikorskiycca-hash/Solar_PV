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
}

internal sealed class WorkspaceAdminSettings
{
    public int SchemaVersion { get; set; } = 1;
    public Dictionary<string, WorkspaceObjectLayout> Objects { get; set; } = new(StringComparer.Ordinal);
}

internal static class WorkspaceAdminStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static string SettingsPath =>
        Path.Combine(UpdaterService.DataDirectory, "Settings", "workspace-admin.json");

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
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        string temporaryPath = SettingsPath + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(settings, Options));
        File.Move(temporaryPath, SettingsPath, true);
    }
}
