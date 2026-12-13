using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Data;
using System.Windows.Input;
using MediaColor = System.Windows.Media.Color;
using MediaColorConverter = System.Windows.Media.ColorConverter;
using MediaSolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace ExplorerTemplate.WorkspaceAdmin;

public partial class WorkspaceAdminWindow : Window
{
    private readonly MainWindow _ownerWindow;
    private WorkspaceAdminSettings _settings;
    private IReadOnlyDictionary<string, string> _workspaceColors =
        new Dictionary<string, string>(StringComparer.Ordinal);

    private static readonly IReadOnlyDictionary<string, string> PalettePartNames =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["scene"] = "Сцена",
            ["trees"] = "Деревья",
            ["tree1"] = "Дерево 1",
            ["tree2"] = "Дерево 2",
            ["tree3"] = "Дерево 3",
            ["house"] = "Дом",
            ["solarPanels"] = "Солнечные панели",
            ["panel1"] = "Панель 1",
            ["panel2"] = "Панель 2",
            ["inverter"] = "Инвертор",
            ["grid"] = "Электросеть",
            ["battery"] = "Аккумулятор",
            ["chart"] = "График",
            ["list"] = "Список",
            ["overlay"] = "Наложение",
            ["background"] = "Фон",
            ["sky"] = "Небо",
            ["sun"] = "Солнце",
            ["ray"] = "Лучи",
            ["landscape"] = "Ландшафт",
            ["far"] = "Дальний план",
            ["front"] = "Передний план",
            ["middle"] = "Средний план",
            ["title"] = "Заголовок",
            ["text"] = "Текст",
            ["cell"] = "Ячейка",
            ["footer"] = "Нижняя строка",
            ["status"] = "Статус",
            ["indicator"] = "Индикатор",
            ["wall"] = "Стены",
            ["roof"] = "Крыша",
            ["leftWindow"] = "Левое окно",
            ["rightWindow"] = "Правое окно",
            ["sideWindow"] = "Боковое окно",
            ["window"] = "Окно",
            ["detail"] = "Детали",
            ["door"] = "Дверь",
            ["handle"] = "Ручка",
            ["trunk"] = "Ствол",
            ["shadow"] = "Тень",
            ["foliage"] = "Листва",
            ["dark"] = "Тёмная часть",
            ["base"] = "Основная часть",
            ["highlight"] = "Светлый акцент",
            ["frame"] = "Рамка",
            ["surface"] = "Поверхность",
            ["cells"] = "Ячейки",
            ["mount"] = "Опоры",
            ["label"] = "Подпись",
            ["power"] = "Мощность",
            ["body"] = "Корпус",
            ["display"] = "Дисплей",
            ["warning"] = "Предупреждение",
            ["ok"] = "Норма",
            ["button"] = "Кнопки",
            ["caption"] = "Подпись",
            ["tower"] = "Опора ЛЭП",
            ["wire"] = "Провода",
            ["insulator"] = "Изоляторы",
            ["grid"] = "Сетка",
            ["axis"] = "Ось",
            ["series"] = "Ряд",
            ["voltage"] = "Напряжение",
            ["energy"] = "Энергия",
            ["number"] = "Номер",
            ["soc"] = "Уровень заряда",
            ["track"] = "Шкала",
            ["fill"] = "Заливка",
            ["stroke"] = "Контур",
            ["gradient"] = "Градиент",
            ["top"] = "Верхняя часть",
            ["bottom"] = "Нижняя часть",
            ["primary"] = "Основной текст"
        };

    private static readonly IReadOnlyDictionary<string, string> ExactPaletteNames =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["house.window.detail.fill"] = "Детали окон — заливка",
            ["house.leftWindow.detail.stroke"] = "Левое окно — детали — контур",
            ["house.rightWindow.detail.stroke"] = "Правое окно — детали — контур",
            ["scene.sky.gradient.middle"] = "Небо — градиент — средняя часть"
        };

    public WorkspaceAdminWindow(MainWindow owner, string? selectedObjectId = null)
    {
        _ownerWindow = owner;
        _settings = WorkspaceAdminStore.Load();
        InitializeComponent();
        WorkspaceAdminEntry[] allEntries = WorkspaceObjectRegistry.All
            .Select(x => new WorkspaceAdminEntry(
                x.Id, x.DisplayName, x.Description, "Основные группы", x.PalettePrefix, true, null, null))
            .Concat(WorkspaceSceneController.GetEditableElements(owner.WorkspaceRoot).Select(element =>
            {
                WorkspaceObjectDescriptor parent = WorkspaceObjectRegistry.Find(element.GroupId)!;
                return new WorkspaceAdminEntry(
                    element.Id, element.DisplayName, element.Description, parent.DisplayName, parent.PalettePrefix, false, element, null);
            }))
            .Concat(WorkspaceSceneController.GetEditableTextElements(owner.WorkspaceRoot).Select(textElement =>
            {
                WorkspaceObjectDescriptor parent = WorkspaceObjectRegistry.Find(textElement.GroupId)!;
                return new WorkspaceAdminEntry(
                    textElement.Id, textElement.DisplayName, "Самостоятельный текстовый блок рабочей зоны.",
                    parent.DisplayName, parent.PalettePrefix, false, null, textElement);
            }))
            .ToArray();

        // Если редактор открыт двойным щелчком по объекту, оставляем в нём только этот объект.
        WorkspaceAdminEntry[] entries = selectedObjectId is null
            ? allEntries
            : allEntries.Where(x => string.Equals(x.Id, selectedObjectId, StringComparison.Ordinal)).ToArray();

        var groupedEntries = CollectionViewSource.GetDefaultView(entries);
        groupedEntries.GroupDescriptions?.Add(new PropertyGroupDescription(nameof(WorkspaceAdminEntry.GroupName)));
        ObjectsList.ItemsSource = groupedEntries;

        if (entries.Length > 0)
        {
            ObjectsList.SelectedItem = entries[0];
            Title = $"Редактирование: {entries[0].DisplayName}";
        }
        else if (selectedObjectId is not null)
        {
            StatusText.Text = "Не удалось найти выбранный объект сцены.";
        }
    }

    private void ObjectsList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        LoadSelectedObject();

    private void LoadSelectedObject()
    {
        if (ObjectsList.SelectedItem is not WorkspaceAdminEntry entry)
            return;

        ObjectTitle.Text = entry.DisplayName;
        ObjectDescription.Text = entry.Description;
        if (entry.IsGroup)
            WorkspaceSceneController.HighlightObject(_ownerWindow.WorkspaceRoot, entry.Id);
        else if (entry.TextElement is not null)
            WorkspaceSceneController.Highlight(entry.TextElement.Element);
        else if (entry.SceneElement is not null)
            WorkspaceSceneController.Highlight(entry.SceneElement.Element);
        _workspaceColors = ThemeManager.ReadWorkspaceColors();
        PaletteList.ItemsSource = _workspaceColors
            .Where(x => x.Key.StartsWith(entry.PalettePrefix, StringComparison.Ordinal))
            .OrderBy(x => x.Key, StringComparer.Ordinal)
            .Select(x => new WorkspacePaletteEntry(
                x.Key,
                GetPaletteDisplayName(x.Key, entry.PalettePrefix),
                x.Value,
                new MediaSolidColorBrush(ParseColor(x.Value))))
            .ToArray();

        SelectedColorNameText.Text = "";
        SelectedKeyText.Text = "";
        SelectedValueText.Text = "";
        SelectedColorPreview.Background = null;

        double scaleX;
        double scaleY;
        bool isLocked;
        bool isVisible;
        System.Windows.Size baseSize;
        if (entry.IsGroup)
        {
            _settings.Objects.TryGetValue(entry.Id, out WorkspaceObjectLayout? layout);
            layout ??= new WorkspaceObjectLayout();
            scaleX = layout.ScaleX;
            scaleY = layout.ScaleY;
            isLocked = _ownerWindow.IsWorkspaceItemLocked(entry.Id);
            isVisible = layout.IsVisible;
            baseSize = WorkspaceSceneController.GetObjectBaseSize(_ownerWindow.WorkspaceRoot, entry.Id);
        }
        else if (entry.TextElement is not null)
        {
            _settings.Texts.TryGetValue(entry.Id, out WorkspaceTextSettings? textSettings);
            baseSize = WorkspaceSceneController.GetTextBaseSize(entry.TextElement.Element);
            scaleX = textSettings?.Width is double savedWidth ? savedWidth / baseSize.Width : 1;
            scaleY = textSettings?.Height is double savedHeight ? savedHeight / baseSize.Height : 1;
            isLocked = _ownerWindow.IsWorkspaceItemLocked(entry.Id);
            isVisible = textSettings?.IsVisible ?? entry.TextElement.Element.Visibility == Visibility.Visible;
        }
        else
        {
            _settings.Elements.TryGetValue(entry.Id, out WorkspaceElementLayout? layout);
            layout ??= new WorkspaceElementLayout();
            scaleX = layout.ScaleX;
            scaleY = layout.ScaleY;
            isLocked = _ownerWindow.IsWorkspaceItemLocked(entry.Id);
            isVisible = layout.IsVisible;
            baseSize = WorkspaceSceneController.GetElementBaseSize(entry.SceneElement!.Element);
        }
        WidthBox.Text = (baseSize.Width * scaleX).ToString(CultureInfo.InvariantCulture);
        HeightBox.Text = (baseSize.Height * scaleY).ToString(CultureInfo.InvariantCulture);
        LockedBox.IsChecked = isLocked;
        LockedBox.IsEnabled = !_ownerWindow.IsWorkspaceItemInheritedLocked(entry.Id);
        VisibleBox.IsChecked = isVisible;
        StatusText.Text = $"Настраиваемых цветов: {PaletteList.Items.Count}.";
    }

    private void PaletteList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PaletteList.SelectedItem is not WorkspacePaletteEntry entry)
            return;

        SelectedColorNameText.Text = entry.DisplayName;
        SelectedKeyText.Text = entry.Key;
        SelectedValueText.Text = entry.Value;
        SelectedColorPreview.Background = entry.PreviewBrush;
    }

    private void ChooseColor_Click(object sender, RoutedEventArgs e)
    {
        if (PaletteList.SelectedItem is not WorkspacePaletteEntry entry)
        {
            StatusText.Text = "Сначала выберите часть объекта.";
            return;
        }

        try
        {
            MediaColor currentColor = ParseColor(entry.Value);
            var ownerHandle = new WindowInteropHelper(this).Handle;
            if (!NativeColorDialog.TryChoose(currentColor, ownerHandle, out string selectedColorValue))
                return;

            // Системный диалог выбирает RGB; исходная прозрачность параметра сохраняется.
            WorkspaceAdminStore.ExecuteChange(() => ThemeManager.UpdateWorkspaceColor(entry.Key, selectedColorValue));

            LoadSelectedObject();
            PaletteList.SelectedItem = PaletteList.Items
                .Cast<WorkspacePaletteEntry>()
                .FirstOrDefault(x => string.Equals(x.Key, entry.Key, StringComparison.Ordinal));
            StatusText.Text = $"Цвет «{entry.DisplayName}» применён и сохранён.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Не удалось изменить цвет: {ex.Message}";
        }
    }

    internal static MediaColor ParseColor(string value)
    {
        object? parsed = MediaColorConverter.ConvertFromString(value);
        return parsed is MediaColor color
            ? color
            : throw new InvalidDataException($"Не удалось прочитать цвет «{value}».");
    }

    internal static string GetPaletteDisplayName(string key, string prefix)
    {
        if (ExactPaletteNames.TryGetValue(key, out string? exactName))
            return exactName;

        string relativeKey = key.StartsWith(prefix, StringComparison.Ordinal)
            ? key[prefix.Length..]
            : key;
        string[] parts = relativeKey.Split('.', StringSplitOptions.RemoveEmptyEntries);
        string[] names = parts
            .Select((part, index) => part == "middle" && index > 0
                ? parts[index - 1] == "landscape" ? "Средний план" : "Средняя часть"
                : PalettePartNames.TryGetValue(part, out string? name) ? name : part)
            .ToArray();

        if (names.Length == 0)
            return "Цвет объекта";

        names[0] = char.ToUpper(names[0][0], CultureInfo.GetCultureInfo("ru-RU")) +
                   names[0][1..];
        return string.Join(" — ", names);
    }

    private void SaveLayout_Click(object sender, RoutedEventArgs e)
    {
        if (ObjectsList.SelectedItem is not WorkspaceAdminEntry entry)
            return;

        if (!TryReadNumber(WidthBox.Text, out double width) ||
            !TryReadNumber(HeightBox.Text, out double height))
        {
            StatusText.Text = "Введите корректные значения ширины и высоты. Используйте точку как десятичный разделитель.";
            return;
        }

        System.Windows.Size baseSize = entry.IsGroup
            ? WorkspaceSceneController.GetObjectBaseSize(_ownerWindow.WorkspaceRoot, entry.Id)
            : entry.TextElement is not null
                ? WorkspaceSceneController.GetTextBaseSize(entry.TextElement.Element)
                : WorkspaceSceneController.GetElementBaseSize(entry.SceneElement!.Element);
        double scaleX = width / baseSize.Width;
        double scaleY = height / baseSize.Height;
        bool invalidSize = width <= 0 || height <= 0 ||
            (entry.TextElement is null && (scaleX is < 0.1 or > 5 || scaleY is < 0.1 or > 5)) ||
            (entry.TextElement is not null && (width is < 4 or > 2000 || height is < 4 or > 2000));
        if (invalidSize)
        {
            StatusText.Text = entry.TextElement is not null
                ? "Ширина и высота текстового блока должны быть от 4 до 2000."
                : "Размеры графического элемента должны соответствовать масштабу от 0,1 до 5.";
            return;
        }

        if (entry.IsGroup)
        {
            _settings.Objects.TryGetValue(entry.Id, out WorkspaceObjectLayout? previous);
            _settings.Objects[entry.Id] = new WorkspaceObjectLayout
            {
                OffsetX = previous?.OffsetX ?? 0,
                OffsetY = previous?.OffsetY ?? 0,
                ScaleX = scaleX,
                ScaleY = scaleY,
                IsVisible = VisibleBox.IsChecked == true,
                IsLocked = LockedBox.IsChecked == true
            };
        }
        else if (entry.TextElement is not null)
        {
            _settings.Texts.TryGetValue(entry.Id, out WorkspaceTextSettings? previous);
            _settings.Texts[entry.Id] = new WorkspaceTextSettings
            {
                Text = previous?.Text,
                FontSize = previous?.FontSize,
                FontFamily = previous?.FontFamily,
                ForegroundPaletteKey = previous?.ForegroundPaletteKey,
                BackgroundPaletteKey = previous?.BackgroundPaletteKey,
                IsVisible = VisibleBox.IsChecked == true,
                OffsetX = previous?.OffsetX ?? 0,
                OffsetY = previous?.OffsetY ?? 0,
                Width = width,
                Height = height,
                IsLocked = LockedBox.IsEnabled ? LockedBox.IsChecked == true : previous?.IsLocked
            };
        }
        else
        {
            _settings.Elements.TryGetValue(entry.Id, out WorkspaceElementLayout? previous);
            _settings.Elements[entry.Id] = new WorkspaceElementLayout
            {
                OffsetX = previous?.OffsetX ?? 0,
                OffsetY = previous?.OffsetY ?? 0,
                ScaleX = scaleX,
                ScaleY = scaleY,
                IsVisible = VisibleBox.IsChecked == true,
                IsLocked = LockedBox.IsEnabled ? LockedBox.IsChecked == true : previous?.IsLocked
            };
        }

        try
        {
            WorkspaceAdminStore.Save(_settings);
            _ownerWindow.ApplyWorkspaceAdminSettings(_settings);
            StatusText.Text = $"Размеры и состояние элемента «{entry.DisplayName}» применены и сохранены.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Не удалось сохранить настройки объекта: {ex.Message}";
        }
    }

    private static bool TryReadNumber(string value, out double result) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result) &&
        double.IsFinite(result);

    private void ObjectsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ObjectsList.SelectedItem is not WorkspaceAdminEntry entry || entry.TextElement is null)
            return;

        var window = new WorkspaceTextAdminWindow(
            _ownerWindow, entry.TextElement.Element, entry.TextElement.Id) { Owner = this };
        window.ShowDialog();
        _settings = WorkspaceAdminStore.Load();
        LoadSelectedObject();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
