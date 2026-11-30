using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ExplorerTemplate.WorkspaceAdmin;

public partial class WorkspaceAdminWindow : Window
{
    private IReadOnlyDictionary<string, string> _workspaceColors =
        new Dictionary<string, string>(StringComparer.Ordinal);

    public WorkspaceAdminWindow()
    {
        InitializeComponent();
        ObjectsList.ItemsSource = WorkspaceObjectRegistry.All;
        if (ObjectsList.Items.Count > 0)
            ObjectsList.SelectedIndex = 0;
    }

    private void ObjectsList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        LoadSelectedObject();

    private void LoadSelectedObject()
    {
        if (ObjectsList.SelectedItem is not WorkspaceObjectDescriptor descriptor)
            return;

        ObjectTitle.Text = descriptor.DisplayName;
        ObjectDescription.Text = descriptor.Description;
        _workspaceColors = ThemeManager.ReadWorkspaceColors();
        PaletteList.ItemsSource = _workspaceColors
            .Where(x => x.Key.StartsWith(descriptor.PalettePrefix, StringComparison.Ordinal))
            .OrderBy(x => x.Key, StringComparer.Ordinal)
            .Select(x => new WorkspacePaletteEntry(x.Key, x.Value))
            .ToArray();
        SelectedKeyText.Text = "";
        ColorValueBox.Text = "";
        StatusText.Text = $"Параметров палитры: {PaletteList.Items.Count}.";
    }

    private void PaletteList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PaletteList.SelectedItem is not WorkspacePaletteEntry entry)
            return;

        SelectedKeyText.Text = entry.Key;
        ColorValueBox.Text = entry.Value;
    }

    private void SaveColor_Click(object sender, RoutedEventArgs e)
    {
        if (PaletteList.SelectedItem is not WorkspacePaletteEntry entry)
        {
            StatusText.Text = "Сначала выберите параметр цвета.";
            return;
        }

        try
        {
            ThemeManager.UpdateWorkspaceColor(entry.Key, ColorValueBox.Text.Trim());
            LoadSelectedObject();
            PaletteList.SelectedItem = PaletteList.Items
                .Cast<WorkspacePaletteEntry>()
                .FirstOrDefault(x => string.Equals(x.Key, entry.Key, StringComparison.Ordinal));
            StatusText.Text = $"Сохранено: {entry.Key}. Изменение применено к открытой рабочей зоне.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Не удалось сохранить цвет: {ex.Message}";
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
