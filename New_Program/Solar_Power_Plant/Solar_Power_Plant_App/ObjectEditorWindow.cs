using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SolarPowerPlant;

internal sealed class ObjectEditorWindow : Window
{
    private readonly UserObjectDefinition _original;
    private readonly ComboBox _type = new();
    private readonly ComboBox _theme = new();
    private readonly ComboBox _shape = new();
    private readonly ComboBox _background = new();
    private readonly TextBox _name = new();
    private readonly TextBox _text = new();
    private readonly TextBox _value = new();
    private readonly TextBox _unit = new();
    private readonly TextBox _x = new();
    private readonly TextBox _y = new();
    private readonly TextBox _width = new();
    private readonly TextBox _height = new();
    private readonly TextBox _textFontSize = new();
    private readonly TextBox _valueFontSize = new();

    public UserObjectDefinition? Result { get; private set; }

    public ObjectEditorWindow(UserObjectDefinition definition, bool isNew)
    {
        _original = definition;
        Title = isNew ? "Добавить объект" : "Редактировать объект";
        Width = 430;
        Height = 650;
        MinWidth = 390;
        MinHeight = 560;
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
        _type.Items.Add(new ComboBoxItem { Content = "Текстовый блок", Tag = "Text" });
        _type.Items.Add(new ComboBoxItem { Content = "Кнопка", Tag = "Button" });
        _type.Items.Add(new ComboBoxItem { Content = "Информационный блок", Tag = "Info" });
        _type.Items.Add(new ComboBoxItem { Content = "Вольтметр", Tag = "Voltmeter" });
        _type.Items.Add(new ComboBoxItem { Content = "Амперметр", Tag = "Ammeter" });
        _type.Items.Add(new ComboBoxItem { Content = "Ваттметр", Tag = "Wattmeter" });
        _type.Items.Add(new ComboBoxItem { Content = "Универсальный индикатор", Tag = "Indicator" });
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

        AddField(fields, "Тип объекта", _type);
        AddField(fields, "Название объекта (в списке)", _name);
        AddField(fields, "Надпись на объекте (отдельно от названия)", _text);
        AddField(fields, "Измеряемое значение", _value);
        AddField(fields, "Единица измерения", _unit);
        AddField(fields, "Цветовая схема", _theme);
        AddField(fields, "Форма", _shape);
        AddField(fields, "Фон объекта", _background);
        AddField(fields, "Положение X", _x);
        AddField(fields, "Положение Y", _y);
        AddField(fields, "Ширина", _width);
        AddField(fields, "Высота", _height);
        AddField(fields, "Размер шрифта текста", _textFontSize);
        AddField(fields, "Размер шрифта показаний", _valueFontSize);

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
        _x.Text = _original.X.ToString("0.##", CultureInfo.InvariantCulture);
        _y.Text = _original.Y.ToString("0.##", CultureInfo.InvariantCulture);
        _width.Text = _original.Width.ToString("0.##", CultureInfo.InvariantCulture);
        _height.Text = _original.Height.ToString("0.##", CultureInfo.InvariantCulture);
        _textFontSize.Text = _original.TextFontSize.ToString("0.##", CultureInfo.InvariantCulture);
        _valueFontSize.Text = _original.ValueFontSize.ToString("0.##", CultureInfo.InvariantCulture);
        SelectTag(_type, _original.Type);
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
            if (_type.SelectedItem is not ComboBoxItem type || _theme.SelectedItem is not ComboBoxItem theme)
                throw new InvalidDataException("Выберите тип объекта и цветовую схему.");
            Result = new UserObjectDefinition
            {
                Id = _original.Id,
                Type = (string)type.Tag,
                Name = _name.Text.Trim(),
                Text = _text.Text,
                Value = _value.Text,
                Unit = _unit.Text,
                ColorTheme = (string)theme.Tag,
                Shape = _shape.SelectedItem is ComboBoxItem shape ? (string)shape.Tag : "auto",
                BackgroundMode = _background.SelectedItem is ComboBoxItem background ? (string)background.Tag : "theme",
                X = Parse(_x.Text, "X"),
                Y = Parse(_y.Text, "Y"),
                Width = Parse(_width.Text, "Ширина"),
                Height = Parse(_height.Text, "Высота"),
                TextFontSize = Parse(_textFontSize.Text, "Размер шрифта текста"),
                ValueFontSize = Parse(_valueFontSize.Text, "Размер шрифта показаний"),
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
