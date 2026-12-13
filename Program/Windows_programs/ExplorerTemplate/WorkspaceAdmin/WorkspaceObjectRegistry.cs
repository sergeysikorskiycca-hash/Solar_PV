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
        new("scene", "Вся фоновая сцена", "Общий фон рабочей зоны и все вложенные графические элементы.", "scene.",
            ["workspace:scene"]),
        new("tree-1", "Дерево 1", "Первая отдельная группа дерева.", "trees.tree1.", ["workspace:tree-1"]),
        new("tree-2", "Дерево 2", "Вторая отдельная группа дерева.", "trees.tree2.", ["workspace:tree-2"]),
        new("tree-3", "Дерево 3", "Третья отдельная группа дерева.", "trees.tree3.", ["workspace:tree-3"]),
        new("house", "Дом", "Стены, крыша, окна, дверь и подписи дома.", "house.", ["workspace:house"]),
        new("solar-panel-1", "Солнечная панель 1", "Первая отдельная графическая группа панели.", "solarPanels.panel1.",
            ["workspace:solar-panel-1"]),
        new("solar-panel-2", "Солнечная панель 2", "Вторая отдельная графическая группа панели.", "solarPanels.panel2.",
            ["workspace:solar-panel-2"]),
        new("inverter", "Инвертор", "Корпус, экран, индикаторы и кнопки инвертора.", "inverter.", ["workspace:inverter"]),
        new("grid", "Электросеть", "Опора, провода, изоляторы и подписи сети.", "grid.", ["workspace:grid"]),
        new("battery", "Аккумулятор", "Корпус, 16 ячеек, напряжение, SOC и подписи.", "battery.", ["workspace:battery"])
    ];

    public static IReadOnlyList<WorkspaceObjectDescriptor> All => Objects;

    public static WorkspaceObjectDescriptor? Find(string? id) =>
        Objects.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.Ordinal));
}
