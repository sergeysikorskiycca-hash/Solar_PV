using System;
using System.Collections.Generic;
using System.Linq;

namespace ExplorerTemplate.WorkspaceAdmin;

internal sealed record WorkspaceObjectDescriptor(
    string Id,
    string DisplayName,
    string Description,
    string PalettePrefix,
    IReadOnlyList<string> VisualTags);

internal static class WorkspaceObjectRegistry
{
    private static readonly WorkspaceObjectDescriptor[] Objects =
    [
        new("scene", "Фоновая сцена", "Небо, солнце, ландшафт и заголовки сцены.", "scene.", []),
        new("trees", "Деревья", "Три независимые графические группы деревьев.", "trees.",
            ["workspace:tree-1", "workspace:tree-2", "workspace:tree-3"]),
        new("house", "Дом", "Стены, крыша, окна, дверь и подписи дома.", "house.", ["workspace:house"]),
        new("solar-panels", "Солнечные панели", "Две отдельные графические группы солнечных панелей.", "solarPanels.",
            ["workspace:solar-panel-1", "workspace:solar-panel-2"]),
        new("inverter", "Инвертор", "Корпус, экран, индикаторы и кнопки инвертора.", "inverter.", ["workspace:inverter"]),
        new("grid", "Электросеть", "Опора, провода, изоляторы и подписи сети.", "grid.", ["workspace:grid"]),
        new("battery", "Аккумулятор", "Корпус, 16 ячеек, напряжение, SOC и подписи.", "battery.", ["workspace:battery"])
    ];

    public static IReadOnlyList<WorkspaceObjectDescriptor> All => Objects;

    public static WorkspaceObjectDescriptor? Find(string? id) =>
        Objects.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.Ordinal));
}
