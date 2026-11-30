using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ExplorerTemplate.WorkspaceAdmin;

public partial class WorkspaceTextAdminWindow : Window
{
    private readonly MainWindow _ownerWindow;
    private readonly TextBlock _target;
    private readonly string _textId;
    private readonly WorkspaceAdminSettings _settings;

    public WorkspaceTextAdminWindow(MainWindow owner, TextBlock target, string textId)
    {
        _ownerWindow = owner;
        _target = target;
        _textId = textId;
        _settings = WorkspaceAdminStore.Load();
        InitializeComponent();

        var colors = ThemeManager.ReadWorkspaceColors();
        var paletteKeys = new[] { "" }.Concat(colors.Keys.OrderBy(x => x, StringComparer.Ordinal)).ToArray();
        ForegroundKeyBox.ItemsSource = paletteKeys;
        BackgroundKeyBox.ItemsSource = paletteKeys;

        FontFamilyBox.ItemsSource = new[]
        {
            "Segoe UI", "Arial", "Tahoma", "Verdana", "Consolas", "Times New Roman"
        };
        TextValueBox.Text = _target.Text;
        FontSizeBox.Text = _target.FontSize.ToString(CultureInfo.InvariantCulture);
        FontFamilyBox.Text = _target.FontFamily.Source;

        if (_settings.Texts.TryGetValue(_textId, out WorkspaceTextSettings? saved))
        {
            ForegroundKeyBox.SelectedItem = saved.ForegroundPaletteKey ?? "";
            BackgroundKeyBox.SelectedItem = saved.BackgroundPaletteKey ?? "";
            VisibleBox.IsChecked = saved.IsVisible ?? _target.Visibility == Visibility.Visible;
        }
        else
        {
            ForegroundKeyBox.SelectedIndex = 0;
            BackgroundKeyBox.SelectedIndex = 0;
            VisibleBox.IsChecked = _target.Visibility == Visibility.Visible;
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

        string fontFamily = FontFamilyBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(fontFamily))
        {
            StatusText.Text = "Укажите название шрифта.";
            return;
        }

        _settings.Texts[_textId] = new WorkspaceTextSettings
        {
            Text = TextValueBox.Text,
            FontSize = fontSize,
            FontFamily = fontFamily,
            ForegroundPaletteKey = ForegroundKeyBox.SelectedItem as string,
            BackgroundPaletteKey = BackgroundKeyBox.SelectedItem as string,
            IsVisible = VisibleBox.IsChecked == true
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
