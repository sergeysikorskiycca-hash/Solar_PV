using System;
using System.Collections.Generic;
using System.Linq;

namespace ExplorerTemplate.WorkspaceAdmin;

internal sealed record WorkspaceObjectDescriptor(
    string Id,
    string DisplayName,
    string Description,
    string PalettePrefix);

internal static class WorkspaceObjectRegistry
{
    private static readonly WorkspaceObjectDescriptor[] Objects =
    [
        new("scene", "Фоновая сцена", "Небо, солнце, ландшафт и заголовки сцены.", "scene."),
        new("trees", "Деревья", "Стволы, кроны, тени и детали деревьев.", "trees."),
        new("house", "Дом", "Стены, крыша, окна, дверь и подписи дома.", "house."),
        new("solar-panels", "Солнечные панели", "Рамы, поверхности, ячейки, крепления и показатели панелей.", "solarPanels."),
        new("inverter", "Инвертор", "Корпус, экран, индикаторы и кнопки инвертора.", "inverter."),
        new("grid", "Электросеть", "Опора, провода, изоляторы и подписи сети.", "grid."),
        new("battery", "Аккумулятор", "Корпус, ячейки, напряжение, SOC и подписи аккумулятора.", "battery.")
    ];

    public static IReadOnlyList<WorkspaceObjectDescriptor> All => Objects;

    public static WorkspaceObjectDescriptor? Find(string? id) =>
        Objects.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.Ordinal));
}
