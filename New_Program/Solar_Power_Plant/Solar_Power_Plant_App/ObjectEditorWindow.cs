using System.IO;
using System.Globalization;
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
    private readonly TextBox _name = new();
    private readonly TextBox _text = new();
    private readonly TextBox _value = new();
    private readonly TextBox _unit = new();
    private readonly TextBox _textFontSize = new();
    private readonly TextBox _valueFontSize = new();
    private readonly TextBox _unitFontSize = new();
    private readonly TextBox _lineSpacingPercent = new();

    public UserObjectDefinition? Result { get; private set; }

    public ObjectEditorWindow(UserObjectDefinition definition, bool isNew)
    {
        _original = definition;
        Title = isNew ? "Добавить показатель" : "Редактировать вольтметр";
        Width = 430;
        Height = 560;
        MinWidth = 390;
        MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush?)FindResource("SystemWindowBackground");
        Foreground = (Brush?)FindResource("SystemWindowText");

        var root = new DockPanel { Margin = new Thickness(14) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var save = new Button { Content = "Сохранить", MinWidth = 95, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 5, 8, 5), IsDefault = true };
        var cancel = new Button { Content = "Отмена", MinWidth = 85, Padding = new Thickness(8, 5, 8, 5), IsCancel = true };
        save.Click += Save_Click;
        cancel.Click += (_, _) => DialogResult = false;
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        var fields = new StackPanel();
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

        AddField(fields, "Название объекта (в списке)", _name);
        AddField(fields, "Надпись на объекте (отдельно от названия)", _text);
        AddField(fields, "Измеряемое значение", _value);
        AddField(fields, "Единица измерения", _unit);
        AddField(fields, "Цветовая схема", _theme);
        AddField(fields, "Форма", _shape);
        AddField(fields, "Фон объекта", _background);
        AddField(fields, "Размер шрифта текста", _textFontSize);
        AddField(fields, "Размер шрифта показаний", _valueFontSize);
        AddField(fields, "Размер шрифта единицы измерения", _unitFontSize);
        AddField(fields, "Межстрочное расстояние (%)", _lineSpacingPercent);

        foreach (var control in fields.Children.OfType<Control>())
        {
            control.Margin = new Thickness(0, 2, 0, 2);
            if (control is TextBox box)
            {
                box.Padding = new Thickness(5, 4, 5, 4);

            }
            else if (control is ComboBox combo)
            {
                combo.Padding = new Thickness(4);

            }
        }

        var scroll = new ScrollViewer { Content = fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        root.Children.Add(scroll);
        Content = root;
        Populate();
    }

    private static void AddField(Panel panel, string caption, Control control)
    {
        panel.Children.Add(new TextBlock { Text = caption, Margin = new Thickness(0, 8, 0, 2), FontWeight = FontWeights.SemiBold });
        panel.Children.Add(control);
    }

    private void Populate()
    {
        _name.Text = _original.Name;
        _text.Text = _original.Text;
        _value.Text = _original.Value;
        _unit.Text = _original.Unit;
        _textFontSize.Text = _original.TextFontSize.ToString("0.##", CultureInfo.InvariantCulture);
        _valueFontSize.Text = _original.ValueFontSize.ToString("0.##", CultureInfo.InvariantCulture);
        _unitFontSize.Text = _original.UnitFontSize.ToString("0.##", CultureInfo.InvariantCulture);
        _lineSpacingPercent.Text = _original.LineSpacingPercent.ToString("0.##", CultureInfo.InvariantCulture);
        SelectTag(_theme, _original.ColorTheme);
        SelectTag(_shape, _original.Shape);
        SelectTag(_background, _original.BackgroundMode);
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
            Result = new UserObjectDefinition
            {
                Id = _original.Id,
                Type = "Voltmeter",
                Name = _name.Text.Trim(),
                Text = _text.Text,
                Value = _value.Text,
                Unit = _unit.Text,
                ColorTheme = (string)theme.Tag,
                Shape = _shape.SelectedItem is ComboBoxItem shape && shape.Tag is string shapeTag
                    ? shapeTag
                    : _original.Shape,
                // Если ComboBox временно теряет выбранный элемент, не сбрасываем
                // сохранённый режим фона на значение по умолчанию.
                BackgroundMode = _background.SelectedItem is ComboBoxItem background && background.Tag is string backgroundMode
                    ? backgroundMode
                    : _original.BackgroundMode,
                X = _original.X,
                Y = _original.Y,
                Width = _original.Width,
                Height = _original.Height,
                TextFontSize = Parse(_textFontSize.Text, "Размер шрифта текста"),
                ValueFontSize = Parse(_valueFontSize.Text, "Размер шрифта показаний"),
                UnitFontSize = Parse(_unitFontSize.Text, "Размер шрифта единицы измерения"),
                LineSpacingPercent = Parse(_lineSpacingPercent.Text, "Межстрочное расстояние"),
                ZIndex = _original.ZIndex
            };
            DialogResult = true;
        }
        catch (Exception exception)
        {
            SystemDialog.Show(this, exception.Message, "Параметры объекта", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static float Parse(string value, string field)
    {
        if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) &&
            !float.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out result))
            throw new InvalidDataException($"Поле «{field}» должно содержать число.");
        return result;
    }
}
