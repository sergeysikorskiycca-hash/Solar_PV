using Microsoft.Win32;
using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using VisualAppBuilder.Models;
using VisualAppBuilder.Services;

namespace VisualAppBuilder
{
    public partial class MainWindow : Window
    {
        private ProjectDocument _project;
        private string _projectPath;
        private DesignElement _selectedElement;
        private DesignElement _draggedElement;
        private Point _dragStart;
        private double _elementStartX;
        private double _elementStartY;

        public MainWindow()
        {
            InitializeComponent();
            _project = ProjectDocument.CreateNew();
            UpdateProjectTitle();
            RenderAllElements();
            SetStatus("Каркас редактора готов. Добавьте первый компонент.");
        }

        private void NewProject_Click(object sender, RoutedEventArgs e)
        {
            if (!ConfirmDiscardChanges()) return;
            _project = ProjectDocument.CreateNew();
            _projectPath = null;
            _selectedElement = null;
            RenderAllElements();
            UpdateInspector();
            UpdateProjectTitle();
            SetStatus("Создан новый проект.");
        }

        private void OpenProject_Click(object sender, RoutedEventArgs e)
        {
            if (!ConfirmDiscardChanges()) return;
            var dialog = new OpenFileDialog
            {
                Title = "Открыть проект Visual App Builder",
                Filter = "Проект Visual App Builder (project.json)|project.json|JSON-файлы (*.json)|*.json|Все файлы (*.*)|*.*",
                CheckFileExists = true
            };
            if (dialog.ShowDialog(this) != true) return;

            try
            {
                var loaded = ProjectStorage.Load(dialog.FileName);
                var errors = ProjectValidator.Validate(loaded);
                if (errors.Count > 0)
                {
                    MessageBox.Show(this, string.Join(Environment.NewLine, errors), "Проект содержит ошибки",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                _project = loaded;
                _projectPath = dialog.FileName;
                _selectedElement = null;
                RenderAllElements();
                UpdateInspector();
                UpdateProjectTitle();
                SetStatus("Проект открыт: " + dialog.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Не удалось открыть проект",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                SetStatus("Ошибка открытия проекта.");
            }
        }

        private void SaveProject_Click(object sender, RoutedEventArgs e)
        {
            SaveProject(false);
        }

        private void SaveAsProject_Click(object sender, RoutedEventArgs e)
        {
            SaveProject(true);
        }

        private void SaveProject(bool forceDialog)
        {
            if (forceDialog || string.IsNullOrWhiteSpace(_projectPath))
            {
                var dialog = new SaveFileDialog
                {
                    Title = "Сохранить проект Visual App Builder",
                    Filter = "Проект Visual App Builder (project.json)|project.json|JSON-файлы (*.json)|*.json",
                    FileName = "project.json",
                    DefaultExt = ".json",
                    AddExtension = true
                };
                if (dialog.ShowDialog(this) != true) return;
                _projectPath = dialog.FileName;
            }

            try
            {
                _project.Name = System.IO.Path.GetFileName(
                    System.IO.Path.GetDirectoryName(_projectPath) ?? "Новый проект");
                var errors = ProjectValidator.Validate(_project);
                if (errors.Count > 0)
                {
                    MessageBox.Show(this, string.Join(Environment.NewLine, errors), "Проверка проекта",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                ProjectStorage.Save(_project, _projectPath);
                UpdateProjectTitle();
                SetStatus("Проект сохранён: " + _projectPath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Ошибка сохранения",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                SetStatus("Ошибка сохранения проекта.");
            }
        }

        private bool ConfirmDiscardChanges()
        {
            if (_project == null || _project.Elements.Count == 0) return true;
            return MessageBox.Show(this,
                "Текущий макет содержит элементы. Продолжить без сохранения?",
                "Подтверждение", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        }

        private void AddLabel_Click(object sender, RoutedEventArgs e)
        {
            AddElement("Label", "Надпись", "Новая надпись", 180, 38);
        }

        private void AddButton_Click(object sender, RoutedEventArgs e)
        {
            AddElement("Button", "Кнопка", "Нажми меня", 140, 42);
        }

        private void AddTextBox_Click(object sender, RoutedEventArgs e)
        {
            AddElement("TextBox", "ПолеВвода", "Введите текст", 220, 38);
        }

        private void AddListBox_Click(object sender, RoutedEventArgs e)
        {
            AddElement("ListBox", "Список", "Элемент 1;Элемент 2;Элемент 3", 220, 110);
        }

        private void AddElement(string type, string prefix, string text, double width, double height)
        {
            var index = _project.Elements.Count + 1;
            var element = new DesignElement
            {
                Id = Guid.NewGuid().ToString("D"),
                Type = type,
                Name = prefix + index.ToString(CultureInfo.InvariantCulture),
                Text = text,
                X = 24 + ((_project.Elements.Count % 4) * 24),
                Y = 24 + ((_project.Elements.Count % 6) * 28),
                Width = width,
                Height = height,
                Foreground = "#FFF2F4F7",
                Background = type == "Label" ? "#00343B45" : "#FF414B59"
            };
            _project.Elements.Add(element);
            _selectedElement = element;
            RenderAllElements();
            UpdateInspector();
            SetStatus("Добавлен компонент " + element.Name + ".");
        }

        private void DeleteElement_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedElement == null) return;
            var name = _selectedElement.Name;
            _project.Elements.Remove(_selectedElement);
            _selectedElement = null;
            RenderAllElements();
            UpdateInspector();
            SetStatus("Удалён компонент " + name + ".");
        }

        private void ApplyProperties_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedElement == null) return;

            double x, y, width, height;
            if (!TryReadNumber(ElementXBox.Text, out x) ||
                !TryReadNumber(ElementYBox.Text, out y) ||
                !TryReadNumber(ElementWidthBox.Text, out width) ||
                !TryReadNumber(ElementHeightBox.Text, out height) ||
                width < 10 || height < 10 || width > 2000 || height > 2000)
            {
                MessageBox.Show(this, "Проверьте координаты и размеры. Ширина и высота должны быть от 10 до 2000.",
                    "Некорректные свойства", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var newName = (ElementNameBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(newName) ||
                _project.Elements.Any(x => x != _selectedElement &&
                    string.Equals(x.Name, newName, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(this, "Имя должно быть непустым и уникальным.", "Некорректное имя",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                ParseColor(ElementForegroundBox.Text);
                ParseColor(ElementBackgroundBox.Text);
            }
            catch
            {
                MessageBox.Show(this, "Цвета должны быть корректными HEX-значениями, например #FFF2F4F7.",
                    "Некорректный цвет", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _selectedElement.Name = newName;
            _selectedElement.Text = ElementTextBox.Text ?? string.Empty;
            _selectedElement.X = x;
            _selectedElement.Y = y;
            _selectedElement.Width = width;
            _selectedElement.Height = height;
            _selectedElement.Foreground = ElementForegroundBox.Text.Trim();
            _selectedElement.Background = ElementBackgroundBox.Text.Trim();
            RenderAllElements();
            UpdateInspector();
            SetStatus("Свойства элемента применены.");
        }

        private void DesignCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource == DesignCanvas)
            {
                _selectedElement = null;
                UpdateInspector();
                RenderAllElements();
            }
        }

        private void Element_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var border = sender as Border;
            if (border == null) return;
            var element = border.Tag as DesignElement;
            if (element == null) return;

            _selectedElement = element;
            _draggedElement = element;
            _dragStart = e.GetPosition(DesignCanvas);
            _elementStartX = element.X;
            _elementStartY = element.Y;
            border.BorderBrush = (Brush)FindResource("AccentBrush");
            border.BorderThickness = new Thickness(2);
            border.CaptureMouse();
            UpdateInspector();
            e.Handled = true;
        }

        private void Element_MouseMove(object sender, MouseEventArgs e)
        {
            if (_draggedElement == null || e.LeftButton != MouseButtonState.Pressed) return;
            var current = e.GetPosition(DesignCanvas);
            var dx = current.X - _dragStart.X;
            var dy = current.Y - _dragStart.Y;
            _draggedElement.X = Math.Max(0, Math.Min(800 - _draggedElement.Width, _elementStartX + dx));
            _draggedElement.Y = Math.Max(0, Math.Min(500 - _draggedElement.Height, _elementStartY + dy));
            var border = sender as Border;
            if (border != null)
            {
                Canvas.SetLeft(border, _draggedElement.X);
                Canvas.SetTop(border, _draggedElement.Y);
            }
        }

        private void Element_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            var border = sender as Border;
            if (border != null) border.ReleaseMouseCapture();
            _draggedElement = null;
            UpdateInspector();
            e.Handled = true;
        }

        private void RenderAllElements()
        {
            DesignCanvas.Children.Clear();
            foreach (var element in _project.Elements)
            {
                var border = new Border
                {
                    Width = element.Width,
                    Height = element.Height,
                    Background = new SolidColorBrush(ParseColorSafe(element.Background, "#FF414B59")),
                    BorderBrush = element == _selectedElement
                        ? (Brush)FindResource("AccentBrush")
                        : new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)),
                    BorderThickness = element == _selectedElement ? new Thickness(2) : new Thickness(1),
                    CornerRadius = new CornerRadius(element.Type == "Button" ? 4 : 2),
                    Tag = element,
                    Cursor = Cursors.SizeAll
                };
                border.Child = CreatePreviewControl(element);
                border.MouseLeftButtonDown += Element_MouseLeftButtonDown;
                border.MouseMove += Element_MouseMove;
                border.MouseLeftButtonUp += Element_MouseLeftButtonUp;
                Canvas.SetLeft(border, element.X);
                Canvas.SetTop(border, element.Y);
                DesignCanvas.Children.Add(border);
            }
        }

        private UIElement CreatePreviewControl(DesignElement element)
        {
            var foreground = new SolidColorBrush(ParseColorSafe(element.Foreground, "#FFF2F4F7"));
            if (element.Type == "Button")
            {
                return new TextBlock
                {
                    Text = element.Text,
                    Foreground = foreground,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(5),
                    IsHitTestVisible = false
                };
            }
            if (element.Type == "TextBox")
            {
                return new TextBlock
                {
                    Text = element.Text,
                    Foreground = foreground,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(7, 3, 3, 3),
                    IsHitTestVisible = false
                };
            }
            if (element.Type == "ListBox")
            {
                var list = new StackPanel { Margin = new Thickness(6), IsHitTestVisible = false };
                foreach (var item in (element.Text ?? string.Empty).Split(';'))
                {
                    list.Children.Add(new TextBlock
                    {
                        Text = "• " + item,
                        Foreground = foreground,
                        Margin = new Thickness(1, 2, 1, 2)
                    });
                }
                return list;
            }
            return new TextBlock
            {
                Text = element.Text,
                Foreground = foreground,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(5),
                TextWrapping = TextWrapping.Wrap,
                IsHitTestVisible = false
            };
        }

        private void UpdateInspector()
        {
            var enabled = _selectedElement != null;
            ElementIdBox.IsEnabled = enabled;
            ElementNameBox.IsEnabled = enabled;
            ElementTextBox.IsEnabled = enabled;
            ElementXBox.IsEnabled = enabled;
            ElementYBox.IsEnabled = enabled;
            ElementWidthBox.IsEnabled = enabled;
            ElementHeightBox.IsEnabled = enabled;
            ElementForegroundBox.IsEnabled = enabled;
            ElementBackgroundBox.IsEnabled = enabled;

            if (!enabled)
            {
                ElementIdBox.Text = string.Empty;
                ElementNameBox.Text = string.Empty;
                ElementTextBox.Text = string.Empty;
                ElementXBox.Text = string.Empty;
                ElementYBox.Text = string.Empty;
                ElementWidthBox.Text = string.Empty;
                ElementHeightBox.Text = string.Empty;
                ElementForegroundBox.Text = string.Empty;
                ElementBackgroundBox.Text = string.Empty;
                return;
            }

            ElementIdBox.Text = _selectedElement.Id;
            ElementNameBox.Text = _selectedElement.Name;
            ElementTextBox.Text = _selectedElement.Text;
            ElementXBox.Text = _selectedElement.X.ToString("0.##", CultureInfo.InvariantCulture);
            ElementYBox.Text = _selectedElement.Y.ToString("0.##", CultureInfo.InvariantCulture);
            ElementWidthBox.Text = _selectedElement.Width.ToString("0.##", CultureInfo.InvariantCulture);
            ElementHeightBox.Text = _selectedElement.Height.ToString("0.##", CultureInfo.InvariantCulture);
            ElementForegroundBox.Text = _selectedElement.Foreground;
            ElementBackgroundBox.Text = _selectedElement.Background;
        }

        private static bool TryReadNumber(string text, out double value)
        {
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                   !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static Color ParseColor(string text)
        {
            var converted = ColorConverter.ConvertFromString(text);
            if (converted == null) throw new FormatException("Empty color.");
            return (Color)converted;
        }

        private static Color ParseColorSafe(string text, string fallback)
        {
            try { return ParseColor(text); }
            catch { return (Color)ColorConverter.ConvertFromString(fallback); }
        }

        private void UpdateProjectTitle()
        {
            ProjectTitleText.Text = _project == null ? string.Empty : _project.Name;
            Title = "Visual App Builder — " + (_project == null ? "Без проекта" : _project.Name);
        }

        private void SetStatus(string message)
        {
            StatusText.Text = message;
        }
    }
}
