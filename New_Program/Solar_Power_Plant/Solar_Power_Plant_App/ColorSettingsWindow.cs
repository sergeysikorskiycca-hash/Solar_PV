using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SolarPowerPlant;

internal sealed class ColorSettingsWindow : Window
{
    private readonly string _palettePath;
    private readonly Dictionary<string, TextBox> _inputs = new(StringComparer.Ordinal);
    private readonly TextBlock _status = new();

    public ColorSettingsWindow(string palettePath)
    {
        _palettePath = palettePath;
        var values = ThemeManager.ReadSystemPalette(_palettePath);

        Title = "Цвета интерфейса";
        Width = 760;
        Height = 720;
        MinWidth = 600;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "SystemWindowBackground");
        SetResourceReference(ForegroundProperty, "SystemWindowText");

        var layout = new DockPanel { LastChildFill = true, Margin = new Thickness(14) };
        Content = layout;

        var header = new TextBlock
        {
            Text = "Системные цвета программы. Список автоматически формируется из всех параметров themes/system/colors.json.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
            FontSize = 14
        };
        header.SetResourceReference(ForegroundProperty, "SystemWindowText");
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);

        var footer = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);

        _status.Text = "Измените значения и нажмите «Сохранить и применить».";
        _status.VerticalAlignment = VerticalAlignment.Center;
        _status.TextWrapping = TextWrapping.Wrap;
        _status.SetResourceReference(ForegroundProperty, "SystemWindowText");
        Grid.SetColumn(_status, 0);
        footer.Children.Add(_status);

        var saveButton = CreateButton("Сохранить и применить");
        saveButton.Click += Save_Click;
        Grid.SetColumn(saveButton, 1);
        footer.Children.Add(saveButton);

        var cancelButton = CreateButton("Отмена");
        cancelButton.Margin = new Thickness(8, 0, 0, 0);
        cancelButton.Click += (_, _) => Close();
        Grid.SetColumn(cancelButton, 2);
        footer.Children.Add(cancelButton);

        var rows = new StackPanel();
        foreach (var (key, value) in values.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });

            var name = new TextBlock
            {
                Text = key,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 8, 0)
            };
            name.SetResourceReference(ForegroundProperty, "SystemWindowText");
            Grid.SetColumn(name, 0);
            row.Children.Add(name);

            var input = new TextBox
            {
                Text = value,
                Padding = new Thickness(6, 4, 6, 4),
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            input.SetResourceReference(Control.BackgroundProperty, "SystemNavigationBackground");
            input.SetResourceReference(Control.ForegroundProperty, "SystemNavigationText");
            input.SetResourceReference(Control.BorderBrushProperty, "SystemBorderBrush");
            Grid.SetColumn(input, 1);
            row.Children.Add(input);

            var preview = new Border
            {
                Width = 30,
                Height = 25,
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            preview.SetResourceReference(Border.BorderBrushProperty, "SystemBorderBrush");
            UpdatePreview(input, preview);
            input.TextChanged += (_, _) => UpdatePreview(input, preview);
            Grid.SetColumn(preview, 2);
            row.Children.Add(preview);

            _inputs.Add(key, input);
            rows.Children.Add(row);
        }

        var scroll = new ScrollViewer
        {
            Content = rows,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        layout.Children.Add(scroll);
    }

    private static Button CreateButton(string caption)
    {
        var button = new Button
        {
            Content = caption,
            Padding = new Thickness(10, 6, 10, 6),
            MinWidth = 112
        };
        button.SetResourceReference(Control.BackgroundProperty, "SystemMenuBackground");
        button.SetResourceReference(Control.ForegroundProperty, "SystemMenuText");
        button.SetResourceReference(Control.BorderBrushProperty, "SystemBorderBrush");
        return button;
    }

    private static bool TryParseColor(string value, out Color color)
    {
        try
        {
            if (ColorConverter.ConvertFromString(value) is Color parsed)
            {
                color = parsed;
                return true;
            }
        }
        catch (FormatException)
        {
        }

        color = default;
        return false;
    }

    private static void UpdatePreview(TextBox input, Border preview)
    {
        if (TryParseColor(input.Text, out var color))
        {
            preview.Background = new SolidColorBrush(color);
            input.ToolTip = null;
        }
        else
        {
            input.ToolTip = "Введите корректное значение цвета.";
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var validated = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, input) in _inputs)
            {
                var value = input.Text.Trim();
                if (string.IsNullOrWhiteSpace(value) || !TryParseColor(value, out _))
                    throw new InvalidDataException($"Некорректное значение цвета: {key}");

                validated.Add(key, value);
            }

            var root = JsonNode.Parse(File.ReadAllText(_palettePath)) as JsonObject
                ?? throw new InvalidDataException("Системная палитра должна иметь корневой JSON-объект.");

            foreach (var (key, value) in validated)
            {
                var segments = key.Split('.');
                var parent = root;
                for (var index = 0; index < segments.Length - 1; index++)
                {
                    parent = parent[segments[index]] as JsonObject
                        ?? throw new InvalidDataException($"Не удалось найти параметр палитры: {key}");
                }

                if (parent[segments[^1]] is not JsonValue)
                    throw new InvalidDataException($"Не удалось обновить параметр палитры: {key}");

                parent[segments[^1]] = JsonValue.Create(value);
            }

            var temporaryPath = _palettePath + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(root, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporaryPath, _palettePath, true);

            ThemeManager.ApplySystemPalette(Application.Current.Resources, _palettePath);
            DialogResult = true;
        }
        catch (Exception exception)
        {
            _status.Text = exception.Message;
            MessageBox.Show(
                "Не удалось сохранить системную палитру:" + Environment.NewLine + exception.Message,
                "Цвета интерфейса",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }
}
