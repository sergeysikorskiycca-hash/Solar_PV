using System.IO;
using System.Globalization;
using SolarPowerPlant.Connections.Devices.ESP8266;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SolarPowerPlant;

internal sealed class ObjectEditorWindow : Window
{
    private readonly UserObjectDefinition _original;
    private readonly ComboBox _theme = new();
    private readonly ComboBox _shape = new();
    private readonly ComboBox _background = new();
    private readonly ComboBox _measurementCount = new();
    private readonly StackPanel _measurementRowsPanel = new();
    private readonly List<MeasurementRowControls> _measurementRows = new();
    private readonly TextBox _name = new();
    private readonly TextBox _text = new();
    private readonly TextBox _textFontSize = new();
    private readonly TextBox _valueFontSize = new();
    private readonly TextBox _unitFontSize = new();
    private readonly TextBox _lineSpacingPercent = new();

    public UserObjectDefinition? Result { get; private set; }

    public ObjectEditorWindow(UserObjectDefinition definition, bool isNew)
    {
        _original = definition;
        UserObjectService.EnsureMeasurements(_original);
        Title = "Добавить показатель";
        Width = 620;
        Height = 720;
        MinWidth = 540;
        MinHeight = 580;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush?)FindResource("SystemWindowBackground");
        Foreground = (Brush?)FindResource("SystemWindowText");

        var root = new DockPanel { Margin = new Thickness(14) };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var save = new Button { Content = "Сохранить", MinWidth = 105, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 6, 10, 6), IsDefault = true };
        var cancel = new Button { Content = "Отмена", MinWidth = 90, Padding = new Thickness(10, 6, 10, 6), IsCancel = true };
        save.Click += Save_Click;
        cancel.Click += (_, _) => DialogResult = false;
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        _theme.Items.Add(new ComboBoxItem { Content = "Синий", Tag = "blue" });
        _theme.Items.Add(new ComboBoxItem { Content = "Зелёный", Tag = "green" });
        _theme.Items.Add(new ComboBoxItem { Content = "Оранжевый", Tag = "orange" });
        _theme.Items.Add(new ComboBoxItem { Content = "Красный", Tag = "red" });
        _theme.Items.Add(new ComboBoxItem { Content = "Светлый", Tag = "light" });
        _shape.Items.Add(new ComboBoxItem { Content = "Автоматическая", Tag = "auto" });
        _shape.Items.Add(new ComboBoxItem { Content = "Прямоугольная", Tag = "rectangle" });
        _shape.Items.Add(new ComboBoxItem { Content = "Скруглённая", Tag = "rounded" });
        _shape.Items.Add(new ComboBoxItem { Content = "Круглая / овальная", Tag = "circle" });
        _background.Items.Add(new ComboBoxItem { Content = "По цветовой схеме", Tag = "theme" });
        _background.Items.Add(new ComboBoxItem { Content = "Прозрачный", Tag = "transparent" });

        var content = new StackPanel { Orientation = Orientation.Vertical };
        content.Children.Add(BuildIdentityGroup());
        content.Children.Add(BuildMeasurementsGroup());
        content.Children.Add(BuildAppearanceGroup());
        content.Children.Add(BuildTypographyGroup());

        var scroll = new ScrollViewer
        {
            Content = content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        root.Children.Add(scroll);
        Content = root;

        Populate();
        _measurementCount.SelectionChanged += MeasurementCount_SelectionChanged;
    }

    private GroupBox BuildIdentityGroup()
    {
        var panel = new StackPanel { Margin = new Thickness(10, 4, 10, 8) };
        AddField(panel, "Название объекта в списке", _name);
        AddField(panel, "Общая надпись над показаниями", _text);
        return new GroupBox { Header = "Основное", Content = panel, Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(6) };
    }

    private GroupBox BuildMeasurementsGroup()
    {
        var panel = new StackPanel { Margin = new Thickness(10, 4, 10, 8) };
        var countLine = new Grid { Margin = new Thickness(0, 4, 0, 10) };
        countLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        countLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        var countLabel = new TextBlock
        {
            Text = "Количество измеряемых значений",
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeights.SemiBold
        };
        Grid.SetColumn(countLabel, 0);
        countLine.Children.Add(countLabel);

        for (var count = 1; count <= 5; count++)
            _measurementCount.Items.Add(new ComboBoxItem { Content = count.ToString(CultureInfo.InvariantCulture), Tag = count });
        _measurementCount.Padding = new Thickness(5, 4, 5, 4);
        Grid.SetColumn(_measurementCount, 1);
        countLine.Children.Add(_measurementCount);
        panel.Children.Add(countLine);

        var header = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        header.Children.Add(new TextBlock { Text = "№", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var valueHeader = new TextBlock { Text = "Источник данных", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(valueHeader, 1);
        header.Children.Add(valueHeader);
        var unitHeader = new TextBlock { Text = "Единица измерения", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(unitHeader, 2);
        header.Children.Add(unitHeader);
        panel.Children.Add(header);
        panel.Children.Add(_measurementRowsPanel);

        var hint = new TextBlock
        {
            Text = "Измерения напряжения, тока и мощности поступают от датчиков через шлюз и коммутатор. Время и дата поступают от DS3231. Для ручного значения доступен отдельный ввод.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.8,
            Margin = new Thickness(0, 8, 0, 0)
        };
        panel.Children.Add(hint);
        return new GroupBox { Header = "Измеряемые значения", Content = panel, Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(6) };
    }

    private GroupBox BuildAppearanceGroup()
    {
        var panel = new Grid { Margin = new Thickness(10, 4, 10, 8) };
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        AddGridField(panel, 0, 0, "Цветовая схема", _theme);
        AddGridField(panel, 0, 1, "Форма объекта", _shape);
        AddGridField(panel, 1, 0, "Фон объекта", _background);
        return new GroupBox { Header = "Оформление", Content = panel, Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(6) };
    }

    private GroupBox BuildTypographyGroup()
    {
        var panel = new Grid { Margin = new Thickness(10, 4, 10, 8) };
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        AddGridField(panel, 0, 0, "Шрифт общей надписи", _textFontSize);
        AddGridField(panel, 0, 1, "Шрифт показаний", _valueFontSize);
        AddGridField(panel, 1, 0, "Шрифт единиц измерения", _unitFontSize);
        AddGridField(panel, 1, 1, "Межстрочное расстояние (%)", _lineSpacingPercent);
        return new GroupBox { Header = "Размеры текста", Content = panel, Margin = new Thickness(0, 0, 0, 4), Padding = new Thickness(6) };
    }

    private static void AddField(Panel panel, string caption, Control control)
    {
        panel.Children.Add(new TextBlock { Text = caption, Margin = new Thickness(0, 8, 0, 3), FontWeight = FontWeights.SemiBold });
        control.Margin = new Thickness(0, 0, 0, 3);
        if (control is TextBox box)
            box.Padding = new Thickness(6, 5, 6, 5);
        else if (control is ComboBox combo)
            combo.Padding = new Thickness(5);
        panel.Children.Add(control);
    }

    private static void AddGridField(Grid grid, int row, int column, string caption, Control control)
    {
        while (grid.RowDefinitions.Count <= row)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var field = new StackPanel { Margin = new Thickness(0, 4, 10, 4) };
        field.Children.Add(new TextBlock { Text = caption, Margin = new Thickness(0, 0, 0, 3), FontWeight = FontWeights.SemiBold });
        if (control is TextBox box)
            box.Padding = new Thickness(6, 5, 6, 5);
        else if (control is ComboBox combo)
            combo.Padding = new Thickness(5);
        field.Children.Add(control);
        Grid.SetRow(field, row);
        Grid.SetColumn(field, column);
        grid.Children.Add(field);
    }

    private void Populate()
    {
        _name.Text = _original.Name;
        _text.Text = _original.Text;
        _textFontSize.Text = _original.TextFontSize.ToString("0.##", CultureInfo.InvariantCulture);
        _valueFontSize.Text = _original.ValueFontSize.ToString("0.##", CultureInfo.InvariantCulture);
        _unitFontSize.Text = _original.UnitFontSize.ToString("0.##", CultureInfo.InvariantCulture);
        _lineSpacingPercent.Text = _original.LineSpacingPercent.ToString("0.##", CultureInfo.InvariantCulture);
        SelectTag(_theme, _original.ColorTheme);
        SelectTag(_shape, _original.Shape);
        SelectTag(_background, _original.BackgroundMode);

        var count = Math.Clamp(_original.Measurements.Count, 1, 5);
        _measurementCount.SelectedItem = _measurementCount.Items.OfType<ComboBoxItem>()
            .First(item => Equals(item.Tag, count));
        RebuildMeasurementRows(_original.Measurements);
    }

    private void MeasurementCount_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var count = (_measurementCount.SelectedItem as ComboBoxItem)?.Tag is int selectedCount
            ? selectedCount
            : 1;
        RebuildMeasurementRows(ReadMeasurementRows());
        while (_measurementRows.Count > count)
        {
            _measurementRows.RemoveAt(_measurementRows.Count - 1);
            _measurementRowsPanel.Children.RemoveAt(_measurementRowsPanel.Children.Count - 1);
        }
        while (_measurementRows.Count < count)
        {
            var next = _measurementRows.Count;
            AddMeasurementRow(next, new MeasurementDefinition { Value = "0", Unit = "", SourceKey = MeasurementSourceCatalog.Manual });
        }
        RenumberMeasurementRows();
    }

    private List<MeasurementDefinition> ReadMeasurementRows() =>
        _measurementRows.Select(row => new MeasurementDefinition
        {
            Value = row.ManualValue.Text,
            Unit = row.Unit.Text,
            SourceKey = (row.Source.SelectedItem as ComboBoxItem)?.Tag as string
                ?? MeasurementSourceCatalog.Manual
        }).ToList();

    private void RebuildMeasurementRows(IReadOnlyList<MeasurementDefinition> measurements)
    {
        _measurementRows.Clear();
        _measurementRowsPanel.Children.Clear();
        foreach (var measurement in measurements.Take(5))
            AddMeasurementRow(_measurementRows.Count, measurement);
    }

    private void AddMeasurementRow(int index, MeasurementDefinition measurement)
    {
        var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        var number = new TextBlock
        {
            Text = (index + 1).ToString(CultureInfo.InvariantCulture),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        };
        Grid.SetColumn(number, 0);
        row.Children.Add(number);

        var valuePanel = new StackPanel();
        var source = new ComboBox { Padding = new Thickness(5), MinHeight = 30, Margin = new Thickness(0, 0, 8, 3) };
        foreach (var option in MeasurementSourceCatalog.Sources)
            source.Items.Add(new ComboBoxItem { Content = option.DisplayName, Tag = option.Key });
        source.SelectedItem = source.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(item => Equals(item.Tag, measurement.SourceKey))
            ?? source.Items.OfType<ComboBoxItem>().First();
        var manualValue = new TextBox
        {
            Text = measurement.Value,
            Padding = new Thickness(6, 5, 6, 5),
            Margin = new Thickness(0, 0, 8, 0)
        };
        valuePanel.Children.Add(source);
        valuePanel.Children.Add(manualValue);
        var unit = new TextBox { Text = measurement.Unit, Padding = new Thickness(6, 5, 6, 5) };
        Grid.SetColumn(valuePanel, 1);
        row.Children.Add(valuePanel);
        Grid.SetColumn(unit, 2);
        row.Children.Add(unit);

        void UpdateSourceControls()
        {
            var manual = MeasurementSourceCatalog.IsManual((source.SelectedItem as ComboBoxItem)?.Tag as string);
            manualValue.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;
            unit.IsEnabled = manual;
            unit.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;
        }
        source.SelectionChanged += (_, _) => UpdateSourceControls();
        UpdateSourceControls();

        _measurementRows.Add(new MeasurementRowControls(number, source, manualValue, unit));
        _measurementRowsPanel.Children.Add(row);
    }

    private void RenumberMeasurementRows()
    {
        for (var index = 0; index < _measurementRows.Count; index++)
            _measurementRows[index].Number.Text = (index + 1).ToString(CultureInfo.InvariantCulture);
    }

    private static void SelectTag(ComboBox combo, string tag)
    {
        combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().FirstOrDefault(item => Equals(item.Tag, tag));
        if (combo.SelectedIndex < 0 && combo.Items.Count > 0)
            combo.SelectedIndex = 0;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_theme.SelectedItem is not ComboBoxItem theme)
                throw new InvalidDataException("Выберите цветовую схему.");

            var measurements = ReadMeasurementRows();
            var valueFontSize = Parse(_valueFontSize.Text, "Размер шрифта показаний");
            var unitFontSize = Parse(_unitFontSize.Text, "Размер шрифта единицы измерения");
            var lineSpacingPercent = Parse(_lineSpacingPercent.Text, "Межстрочное расстояние");
            var requiredHeight = UserObjectService.GetRequiredHeight(
                measurements.Count, valueFontSize, unitFontSize, lineSpacingPercent);
            var height = Math.Max(_original.Height, requiredHeight);
            if (height > 500 || _original.Y + height > 905)
                throw new InvalidDataException("Для выбранного количества строк не хватает высоты в текущем положении объекта. Переместите объект выше или уменьшите размер шрифта.");

            var firstMeasurement = measurements[0];
            Result = new UserObjectDefinition
            {
                Id = _original.Id,
                Type = "Voltmeter",
                Name = _name.Text.Trim(),
                Text = _text.Text,
                Value = firstMeasurement.Value,
                Unit = firstMeasurement.Unit,
                Measurements = measurements,
                ColorTheme = (string)theme.Tag,
                Shape = _shape.SelectedItem is ComboBoxItem shape && shape.Tag is string shapeTag
                    ? shapeTag
                    : _original.Shape,
                BackgroundMode = _background.SelectedItem is ComboBoxItem background && background.Tag is string backgroundMode
                    ? backgroundMode
                    : _original.BackgroundMode,
                X = _original.X,
                Y = _original.Y,
                Width = _original.Width,
                Height = height,
                TextFontSize = Parse(_textFontSize.Text, "Размер шрифта текста"),
                ValueFontSize = valueFontSize,
                UnitFontSize = unitFontSize,
                LineSpacingPercent = lineSpacingPercent,
                ZIndex = _original.ZIndex
            };
            DialogResult = true;
        }
        catch (Exception exception)
        {
            SystemDialog.Show(this, exception.Message, "Параметры показателя", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static float Parse(string value, string field)
    {
        if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) &&
            !float.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out result))
            throw new InvalidDataException($"Поле «{field}» должно содержать число.");
        return result;
    }

    private sealed record MeasurementRowControls(TextBlock Number, ComboBox Source, TextBox ManualValue, TextBox Unit);
}
