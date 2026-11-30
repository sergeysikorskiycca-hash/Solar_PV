using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ExplorerTemplate.WorkspaceAdmin;

public partial class WorkspaceAdminWindow : Window
{
    private readonly MainWindow _ownerWindow;
    private readonly WorkspaceAdminSettings _settings;
    private IReadOnlyDictionary<string, string> _workspaceColors =
        new Dictionary<string, string>(StringComparer.Ordinal);

    public WorkspaceAdminWindow(MainWindow owner, string? selectedObjectId = null)
    {
        _ownerWindow = owner;
        _settings = WorkspaceAdminStore.Load();
        InitializeComponent();
        ObjectsList.ItemsSource = WorkspaceObjectRegistry.All;
        if (selectedObjectId is not null)
            ObjectsList.SelectedItem = WorkspaceObjectRegistry.Find(selectedObjectId);
        if (ObjectsList.SelectedItem is null && ObjectsList.Items.Count > 0)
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

        if (!_settings.Objects.TryGetValue(descriptor.Id, out WorkspaceObjectLayout? layout))
            layout = new WorkspaceObjectLayout();
        LayoutXBox.Text = layout.OffsetX.ToString(CultureInfo.InvariantCulture);
        LayoutYBox.Text = layout.OffsetY.ToString(CultureInfo.InvariantCulture);
        ScaleXBox.Text = layout.ScaleX.ToString(CultureInfo.InvariantCulture);
        ScaleYBox.Text = layout.ScaleY.ToString(CultureInfo.InvariantCulture);
        VisibleBox.IsChecked = layout.IsVisible;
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

    private void SaveLayout_Click(object sender, RoutedEventArgs e)
    {
        if (ObjectsList.SelectedItem is not WorkspaceObjectDescriptor descriptor)
            return;

        if (!TryReadNumber(LayoutXBox.Text, out double offsetX) ||
            !TryReadNumber(LayoutYBox.Text, out double offsetY) ||
            !TryReadNumber(ScaleXBox.Text, out double scaleX) ||
            !TryReadNumber(ScaleYBox.Text, out double scaleY))
        {
            StatusText.Text = "Введите корректные числовые значения. Используйте точку как десятичный разделитель.";
            return;
        }

        if (Math.Abs(offsetX) > 1000 || Math.Abs(offsetY) > 1000 ||
            scaleX is < 0.1 or > 5 || scaleY is < 0.1 or > 5)
        {
            StatusText.Text = "Смещение должно быть от -1000 до 1000, масштаб — от 0,1 до 5.";
            return;
        }

        _settings.Objects[descriptor.Id] = new WorkspaceObjectLayout
        {
            OffsetX = offsetX,
            OffsetY = offsetY,
            ScaleX = scaleX,
            ScaleY = scaleY,
            IsVisible = VisibleBox.IsChecked == true
        };

        try
        {
            WorkspaceAdminStore.Save(_settings);
            _ownerWindow.ApplyWorkspaceAdminSettings(_settings);
            StatusText.Text = $"Геометрия объекта «{descriptor.DisplayName}» применена и сохранена.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Не удалось сохранить настройки объекта: {ex.Message}";
        }
    }

    private static bool TryReadNumber(string value, out double result) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result) &&
        double.IsFinite(result);

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
