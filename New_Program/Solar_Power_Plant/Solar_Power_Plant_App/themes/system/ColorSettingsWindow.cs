using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace SolarPowerPlant;

internal sealed class ColorSettingsWindow : Window
{
    private readonly string _palettePath;
    private readonly Dictionary<string, Color> _selectedColors = new(StringComparer.Ordinal);
    private readonly int[] _customColors = new int[16];
    private readonly TextBlock _status = new();

    public ColorSettingsWindow(string palettePath)
    {
        _palettePath = palettePath;
        LoadCustomColors();
        var values = ThemeManager.ReadSystemPalette(_palettePath);
        var descriptions = ReadDescriptions(Path.Combine(Path.GetDirectoryName(_palettePath)!, "README.md"));

        Title = "Цвета интерфейса";
        Width = 720;
        Height = 720;
        MinWidth = 560;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "SystemWindowBackground");
        SetResourceReference(ForegroundProperty, "SystemWindowText");

        var layout = new DockPanel { LastChildFill = true, Margin = new Thickness(16) };
        Content = layout;

        var header = new TextBlock
        {
            Text = "Здесь собраны 10 общих цветов всего интерфейса. Каждый параметр применяется ко всем однотипным элементам во всех окнах.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14),
            FontSize = 14
        };
        header.SetResourceReference(ForegroundProperty, "SystemWindowText");
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);

        var footer = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);

        _status.Text = "Цвета применятся сразу после сохранения.";
        _status.VerticalAlignment = VerticalAlignment.Center;
        _status.TextWrapping = TextWrapping.Wrap;
        _status.SetResourceReference(ForegroundProperty, "SystemWindowText");
        Grid.SetColumn(_status, 0);
        footer.Children.Add(_status);

        var saveButton = CreateButton("Сохранить");
        saveButton.Click += Save_Click;
        Grid.SetColumn(saveButton, 1);
        footer.Children.Add(saveButton);

        var cancelButton = CreateButton("Отмена");
        cancelButton.Margin = new Thickness(8, 0, 0, 0);
        cancelButton.Click += (_, _) => Close();
        Grid.SetColumn(cancelButton, 2);
        footer.Children.Add(cancelButton);

        var groups = new StackPanel();
        var groupedValues = values
            .GroupBy(item => GetGroupName(item.Key))
            .OrderBy(group => group.Key, StringComparer.CurrentCulture);

        foreach (var group in groupedValues)
        {
            var groupTitle = new TextBlock
            {
                Text = group.Key,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(2, 12, 0, 6)
            };
            groupTitle.SetResourceReference(ForegroundProperty, "SystemWindowText");
            groups.Children.Add(groupTitle);

            foreach (var (key, value) in group.OrderBy(item => GetFriendlyName(item.Key, descriptions), StringComparer.CurrentCulture))
            {
                if (!TryParseColor(value, out var initialColor))
                    throw new InvalidDataException($"В системной палитре задан некорректный цвет для области «{GetFriendlyName(key, descriptions)}».");

                _selectedColors.Add(key, initialColor);

                var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var name = new TextBlock
                {
                    Text = GetFriendlyName(key, descriptions),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(4, 5, 12, 5)
                };
                name.SetResourceReference(ForegroundProperty, "SystemWindowText");
                Grid.SetColumn(name, 0);
                row.Children.Add(name);

                var preview = new Border
                {
                    Width = 42,
                    Height = 28,
                    CornerRadius = new CornerRadius(3),
                    BorderThickness = new Thickness(1),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Background = new SolidColorBrush(initialColor)
                };
                preview.SetResourceReference(Border.BorderBrushProperty, "SystemBorderBrush");

                var chooseButton = CreateButton("Выбрать цвет");
                chooseButton.MinWidth = 142;
                chooseButton.HorizontalContentAlignment = HorizontalAlignment.Left;
                var buttonContent = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center
                };
                buttonContent.Children.Add(preview);
                var chooseLabel = new TextBlock
                {
                    Text = "Изменить",
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(9, 0, 0, 0)
                };
                buttonContent.Children.Add(chooseLabel);
                chooseButton.Content = buttonContent;
                chooseButton.ToolTip = $"Изменить: {GetFriendlyName(key, descriptions)}";
                chooseButton.Click += (_, _) => ChooseColor(key, preview);
                Grid.SetColumn(chooseButton, 1);
                row.Children.Add(chooseButton);

                var separator = new Border
                {
                    Height = 1,
                    Margin = new Thickness(0, 3, 0, 3)
                };
                separator.SetResourceReference(Border.BackgroundProperty, "SystemBorderBrush");

                groups.Children.Add(row);
                groups.Children.Add(separator);
            }
        }

        var scroll = new ScrollViewer
        {
            Content = groups,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        layout.Children.Add(scroll);
    }

    private static Dictionary<string, string> ReadDescriptions(string readmePath)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!File.Exists(readmePath))
            return result;

        foreach (var line in File.ReadLines(readmePath))
        {
            if (!line.TrimStart().StartsWith("|", StringComparison.Ordinal))
                continue;

            var columns = line.Split('|');
            if (columns.Length < 4)
                continue;

            var key = columns[1].Trim().Trim('`');
            var description = columns[3].Trim();
            if (key.Contains('.') && !string.IsNullOrWhiteSpace(description))
                result[key] = description;
        }

        return result;
    }

    private static string GetGroupName(string key)
    {
        var group = key.Split('.')[0];
        return group switch
        {
            "window" => "Окна и основной текст",
            "menu" => "Меню",
            "navigation" => "Общие поверхности",
            "surface" => "Общие поверхности",
            "selection" => "Подсветка и выделение",
            "workspace" => "Общие поверхности",
            "status" => "Строка состояния",
            _ => "Другие элементы интерфейса"
        };
    }

    private static string GetFriendlyName(string key, IReadOnlyDictionary<string, string> descriptions)
    {
        if (descriptions.TryGetValue(key, out var description))
            return description;

        var segments = key.Split('.');
        var part = segments[^1] switch
        {
            "background" => "Фон",
            "text" => "Текст",
            "border" => "Границы",
            "hover" => "Подсветка при наведении",
            "selected" => "Выбранный элемент",
            "accent" => "Акцент",
            "foreground" => "Основной цвет элементов",
            _ => "Дополнительный цвет"
        };

        return $"{GetGroupName(key)} — {part}";
    }

    private static Button CreateButton(string caption)
    {
        var button = new Button
        {
            Content = caption,
            Padding = new Thickness(10, 7, 10, 7),
            MinWidth = 112
        };
        return button;
    }

    private void ChooseColor(string key, Border preview)
    {
        var current = _selectedColors[key];
        var pinnedColors = GCHandle.Alloc(_customColors, GCHandleType.Pinned);

        try
        {
            var dialog = new NativeChooseColor
            {
                lStructSize = Marshal.SizeOf<NativeChooseColor>(),
                hwndOwner = new WindowInteropHelper(this).Handle,
                rgbResult = ToColorRef(current),
                lpCustColors = pinnedColors.AddrOfPinnedObject(),
                Flags = ChooseColorRgbInit | ChooseColorFullOpen
            };

            var accepted = ChooseColorW(ref dialog);
            SaveCustomColors();

            if (!accepted)
                return;

            var selected = FromColorRef(dialog.rgbResult);
            _selectedColors[key] = selected;
            preview.Background = new SolidColorBrush(selected);
        }
        finally
        {
            pinnedColors.Free();
        }
    }

    private void LoadCustomColors()
    {
        if (!File.Exists(_palettePath))
            return;

        var root = JsonNode.Parse(File.ReadAllText(_palettePath)) as JsonObject;
        if (root?["customColors"] is not JsonArray savedColors)
            return;

        for (var index = 0; index < Math.Min(savedColors.Count, _customColors.Length); index++)
        {
            if (savedColors[index] is JsonValue value &&
                value.TryGetValue<string>(out var text) &&
                TryParseColor(text, out var color))
            {
                _customColors[index] = ToColorRef(color);
            }
        }
    }

    private void SaveCustomColors()
    {
        var root = JsonNode.Parse(File.ReadAllText(_palettePath)) as JsonObject
            ?? throw new InvalidDataException("Системная палитра повреждена.");

        root["customColors"] = new JsonArray(
            _customColors.Select(value => JsonValue.Create(ToHex(FromColorRef(value)))).ToArray());

        var temporaryPath = _palettePath + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(root, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporaryPath, _palettePath, true);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(_palettePath)) as JsonObject
                ?? throw new InvalidDataException("Системная палитра повреждена.");

            foreach (var (key, color) in _selectedColors)
            {
                var segments = key.Split('.');
                var parent = root;
                for (var index = 0; index < segments.Length - 1; index++)
                {
                    parent = parent[segments[index]] as JsonObject
                        ?? throw new InvalidDataException($"Не удалось найти настройку «{GetFriendlyName(key, ReadDescriptions(Path.Combine(Path.GetDirectoryName(_palettePath)!, "README.md")))}».");
                }

                if (parent[segments[^1]] is not JsonValue)
                    throw new InvalidDataException("Структура системной палитры изменилась. Закройте окно и откройте настройки снова.");

                parent[segments[^1]] = JsonValue.Create(ToHex(color));
            }

            var temporaryPath = _palettePath + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(root, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporaryPath, _palettePath, true);

            ThemeManager.ApplySystemPalette(Application.Current.Resources, _palettePath);
            _status.Text = "Новые цвета сохранены и применены.";
            DialogResult = true;
        }
        catch (Exception exception)
        {
            _status.Text = "Не удалось применить цвета. Проверьте файл системной палитры.";
            SystemDialog.Show(this, 
                "Не удалось сохранить настройки цветов:" + Environment.NewLine + exception.Message,
                "Цвета интерфейса",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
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

    private static string ToHex(Color color) =>
        $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    private static int ToColorRef(Color color) =>
        color.R | (color.G << 8) | (color.B << 16);

    private static Color FromColorRef(int colorRef) =>
        Color.FromRgb(
            (byte)(colorRef & 0xFF),
            (byte)((colorRef >> 8) & 0xFF),
            (byte)((colorRef >> 16) & 0xFF));

    private const int ChooseColorRgbInit = 0x00000001;
    private const int ChooseColorFullOpen = 0x00000002;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeChooseColor
    {
        public int lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hInstance;
        public int rgbResult;
        public IntPtr lpCustColors;
        public int Flags;
        public IntPtr lCustData;
        public IntPtr lpfnHook;
        public IntPtr lpTemplateName;
    }

    [DllImport("comdlg32.dll", EntryPoint = "ChooseColorW", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChooseColorW(ref NativeChooseColor chooseColor);
}
