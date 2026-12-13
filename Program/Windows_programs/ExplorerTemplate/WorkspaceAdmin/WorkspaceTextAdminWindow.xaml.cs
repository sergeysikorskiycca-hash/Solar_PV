using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace ExplorerTemplate.WorkspaceAdmin;

public partial class WorkspaceTextAdminWindow : Window
{
    private readonly MainWindow _ownerWindow;
    private readonly TextBlock _target;
    private readonly string _textId;
    private readonly WorkspaceAdminSettings _settings;
    private WorkspacePaletteEntry _originalForegroundEntry = null!;
    private WorkspacePaletteEntry _originalBackgroundEntry = null!;

    public WorkspaceTextAdminWindow(MainWindow owner, TextBlock target, string textId)
    {
        _ownerWindow = owner;
        _target = target;
        _textId = textId;
        _settings = WorkspaceAdminStore.Load();
        InitializeComponent();

        FontFamilyBox.ItemsSource = new[]
        {
            "Segoe UI", "Arial", "Tahoma", "Verdana", "Consolas", "Times New Roman"
        };
        TextValueBox.Text = _target.Text;
        TargetTitleText.Text = string.IsNullOrWhiteSpace(_target.Text)
            ? "Текстовый элемент рабочей зоны"
            : _target.Text;
        Title = $"Редактор текста — {TargetTitleText.Text}";
        FontSizeBox.Text = _target.FontSize.ToString(CultureInfo.InvariantCulture);
        FontFamilyBox.Text = _target.FontFamily.Source;
        WidthBox.Text = (double.IsFinite(_target.Width) ? _target.Width : _target.ActualWidth)
            .ToString(CultureInfo.InvariantCulture);
        HeightBox.Text = (double.IsFinite(_target.Height) ? _target.Height : _target.ActualHeight)
            .ToString(CultureInfo.InvariantCulture);

        _settings.Texts.TryGetValue(_textId, out WorkspaceTextSettings? saved);
        PopulatePaletteSelectors(saved?.ForegroundPaletteKey, saved?.BackgroundPaletteKey);
        VisibleBox.IsChecked = saved?.IsVisible ?? _target.Visibility == Visibility.Visible;
        LockedBox.IsChecked = _ownerWindow.IsWorkspaceItemLocked(_textId);
        LockedBox.IsEnabled = !_ownerWindow.IsWorkspaceItemInheritedLocked(_textId);
    }

    private void PopulatePaletteSelectors(string? foregroundKey, string? backgroundKey)
    {
        var colors = ThemeManager.ReadWorkspaceColors();
        WorkspacePaletteEntry[] paletteEntries = colors
            .OrderBy(x => x.Key, StringComparer.Ordinal)
            .Select(x => new WorkspacePaletteEntry(
                x.Key,
                WorkspaceAdminWindow.GetPaletteDisplayName(x.Key, string.Empty),
                x.Value,
                new SolidColorBrush(WorkspaceAdminWindow.ParseColor(x.Value))))
            .ToArray();

        _originalForegroundEntry = new WorkspacePaletteEntry(
            string.Empty, "Исходный цвет текста (без изменения)", string.Empty, _target.Foreground);
        _originalBackgroundEntry = new WorkspacePaletteEntry(
            string.Empty, "Исходный фон (без изменения)", string.Empty, _target.Background);

        ForegroundPaletteBox.ItemsSource = new[] { _originalForegroundEntry }.Concat(paletteEntries).ToArray();
        BackgroundPaletteBox.ItemsSource = new[] { _originalBackgroundEntry }.Concat(paletteEntries).ToArray();

        ForegroundPaletteBox.SelectedItem = paletteEntries.FirstOrDefault(x =>
            string.Equals(x.Key, foregroundKey, StringComparison.Ordinal)) ?? _originalForegroundEntry;
        BackgroundPaletteBox.SelectedItem = paletteEntries.FirstOrDefault(x =>
            string.Equals(x.Key, backgroundKey, StringComparison.Ordinal)) ?? _originalBackgroundEntry;
    }

    private void ChooseForegroundColor_Click(object sender, RoutedEventArgs e) =>
        ChoosePaletteColor(ForegroundPaletteBox);

    private void ChooseBackgroundColor_Click(object sender, RoutedEventArgs e) =>
        ChoosePaletteColor(BackgroundPaletteBox);

    private void ChoosePaletteColor(ComboBox paletteSelector)
    {
        if (paletteSelector.SelectedItem is not WorkspacePaletteEntry entry ||
            string.IsNullOrWhiteSpace(entry.Key))
        {
            StatusText.Text = "Сначала выберите цветной образец из списка.";
            return;
        }

        try
        {
            var ownerHandle = new WindowInteropHelper(this).Handle;
            if (!NativeColorDialog.TryChoose(
                    WorkspaceAdminWindow.ParseColor(entry.Value),
                    ownerHandle,
                    out string selectedColorValue))
                return;

            string? foregroundKey = (ForegroundPaletteBox.SelectedItem as WorkspacePaletteEntry)?.Key;
            string? backgroundKey = (BackgroundPaletteBox.SelectedItem as WorkspacePaletteEntry)?.Key;

            WorkspaceAdminStore.ExecuteChange(() =>
                ThemeManager.UpdateWorkspaceColor(entry.Key, selectedColorValue));

            PopulatePaletteSelectors(foregroundKey, backgroundKey);
            StatusText.Text = $"Цвет «{entry.DisplayName}» изменён и сохранён в общей палитре.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Не удалось изменить цвет: {ex.Message}";
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!double.TryParse(FontSizeBox.Text, NumberStyles.Float,
                CultureInfo.InvariantCulture, out double fontSize) ||
            !double.IsFinite(fontSize) || fontSize is < 6 or > 72)
        {
            StatusText.Text = "Размер шрифта должен быть от 6 до 72.";
            return;
        }

        if (!double.TryParse(WidthBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double width) ||
            !double.TryParse(HeightBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double height) ||
            !double.IsFinite(width) || !double.IsFinite(height) ||
            width is < 4 or > 2000 || height is < 4 or > 2000)
        {
            StatusText.Text = "Ширина и высота текстового блока должны быть от 4 до 2000.";
            return;
        }

        string fontFamily = FontFamilyBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(fontFamily))
        {
            StatusText.Text = "Укажите название шрифта.";
            return;
        }

        string? foregroundKey = (ForegroundPaletteBox.SelectedItem as WorkspacePaletteEntry)?.Key;
        string? backgroundKey = (BackgroundPaletteBox.SelectedItem as WorkspacePaletteEntry)?.Key;
        _settings.Texts.TryGetValue(_textId, out WorkspaceTextSettings? previous);
        _settings.Texts[_textId] = new WorkspaceTextSettings
        {
            Text = TextValueBox.Text,
            FontSize = fontSize,
            FontFamily = fontFamily,
            Width = width,
            Height = height,
            ForegroundPaletteKey = string.IsNullOrWhiteSpace(foregroundKey) ? null : foregroundKey,
            BackgroundPaletteKey = string.IsNullOrWhiteSpace(backgroundKey) ? null : backgroundKey,
            IsVisible = VisibleBox.IsChecked == true,
            OffsetX = previous?.OffsetX ?? 0,
            OffsetY = previous?.OffsetY ?? 0,
            IsLocked = LockedBox.IsEnabled ? LockedBox.IsChecked == true : previous?.IsLocked
        };

        try
        {
            WorkspaceAdminStore.Save(_settings);
            _ownerWindow.ApplyWorkspaceAdminSettings(_settings);
            StatusText.Text = "Изменения применены и сохранены.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Ошибка сохранения: {ex.Message}";
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
