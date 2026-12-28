using Microsoft.Win32;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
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
        private readonly ProjectCommandManager _commands;
        private readonly DispatcherTimer _recoveryTimer;
        private bool _isRenderingTree;

        public MainWindow()
        {
            InitializeComponent();
            _commands = new ProjectCommandManager();
            _recoveryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _recoveryTimer.Tick += RecoveryTimer_Tick;

            _project = ProjectDocument.CreateNew();
            RestoreLastSessionIfAvailable();
            UpdateProjectTitle();
            RenderAllElements();
            UpdateInspector();
            UpdateHistoryButtons();
            SetStatus("Каркас редактора готов. Добавьте первый компонент.");
        }

        private void RestoreLastSessionIfAvailable()
        {
            RecoveryEnvelope recovery;
            if (!RecoveryService.TryLoad(out recovery)) return;

            var answer = MessageBox.Show(this,
                "Найдена автоматически сохранённая сессия. Восстановить её?",
                "Восстановление проекта", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                RecoveryService.Clear();
                return;
            }

            var errors = ProjectValidator.Validate(recovery.Project);
            if (errors.Count > 0)
            {
                MessageBox.Show(this, "Автоматическая копия повреждена или несовместима:\n" +
                    string.Join(Environment.NewLine, errors), "Восстановление невозможно",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                RecoveryService.Clear();
                return;
            }

            _project = recovery.Project;
            _projectPath = recovery.ProjectPath;
            _commands.MarkDirtyOnLoad();
            SetStatus("Восстановлена последняя автоматически сохранённая сессия.");
        }

        private void NewProject_Click(object sender, RoutedEventArgs e)
        {
            if (!ConfirmDiscardChanges()) return;
            _project = ProjectDocument.CreateNew();
            _projectPath = null;
            _selectedElement = null;
            _commands.Clear();
            RecoveryService.Clear();
            RenderAllElements();
            UpdateInspector();
            UpdateProjectTitle();
            UpdateHistoryButtons();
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
                _commands.Clear();
                RecoveryService.Clear();
                RenderAllElements();
                UpdateInspector();
                UpdateProjectTitle();
                UpdateHistoryButtons();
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

        private bool SaveProject(bool forceDialog)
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
                if (dialog.ShowDialog(this) != true) return false;
                _projectPath = dialog.FileName;
            }

            try
            {
                _project.Name = Path.GetFileName(Path.GetDirectoryName(_projectPath) ?? "Новый проект");
                var errors = ProjectValidator.Validate(_project);
                if (errors.Count > 0)
                {
                    MessageBox.Show(this, string.Join(Environment.NewLine, errors), "Проверка проекта",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return false;
                }

                ProjectStorage.Save(_project, _projectPath);
                _commands.MarkSaved();
                RecoveryService.Clear();
                UpdateProjectTitle();
                UpdateHistoryButtons();
                SetStatus("Проект сохранён: " + _projectPath);
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Ошибка сохранения",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                SetStatus("Ошибка сохранения проекта.");
                return false;
            }
        }

        private bool ConfirmDiscardChanges()
        {
            if (!_commands.IsDirty) return true;
            var result = MessageBox.Show(this,
                "Проект изменён. Сохранить изменения перед продолжением?",
                "Несохранённые изменения", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (result == MessageBoxResult.Yes) return SaveProject(false);
            return result == MessageBoxResult.No;
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!ConfirmDiscardChanges())
            {
                e.Cancel = true;
                return;
            }
            _recoveryTimer.Stop();
            RecoveryService.Clear();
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
            ExecuteCommand(new AddElementCommand(element, _project.Elements.Count));
            _selectedElement = FindElement(element.Id);
            RenderAllElements();
            UpdateInspector();
            SetStatus("Добавлен компонент " + element.Name + ".");
        }

        private void DeleteElement_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedElement == null) return;
            var name = _selectedElement.Name;
            var index = _project.Elements.IndexOf(_selectedElement);
            ExecuteCommand(new RemoveElementCommand(_selectedElement, index));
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
                _project.Elements.Any(elementItem => elementItem != _selectedElement &&
                    string.Equals(elementItem.Name, newName, StringComparison.OrdinalIgnoreCase)))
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

            var before = CloneElement(_selectedElement);
            var after = CloneElement(_selectedElement);
            after.Name = newName;
            after.Text = ElementTextBox.Text ?? string.Empty;
            after.X = x;
            after.Y = y;
            after.Width = width;
            after.Height = height;
            after.Foreground = ElementForegroundBox.Text.Trim();
            after.Background = ElementBackgroundBox.Text.Trim();

            ExecuteCommand(new UpdateElementCommand(before, after));
            _selectedElement = FindElement(after.Id);
            RenderAllElements();
            UpdateInspector();
            SetStatus("Свойства элемента применены.");
        }

        private void Undo_Click(object sender, RoutedEventArgs e)
        {
            if (!_commands.Undo(_project)) return;
            ResolveSelectedElement();
            RenderAllElements();
            UpdateInspector();
            RefreshDirtyState();
            UpdateHistoryButtons();
            SetStatus("Последнее действие отменено.");
        }

        private void Redo_Click(object sender, RoutedEventArgs e)
        {
            if (!_commands.Redo(_project)) return;
            ResolveSelectedElement();
            RenderAllElements();
            UpdateInspector();
            RefreshDirtyState();
            UpdateHistoryButtons();
            SetStatus("Действие повторено.");
        }

        private void ExecuteCommand(IProjectCommand command)
        {
            _commands.Execute(command, _project);
            RefreshDirtyState();
            UpdateHistoryButtons();
        }

        private void RefreshDirtyState()
        {
            UpdateProjectTitle();
            if (_commands.IsDirty || _draggedElement != null)
                _recoveryTimer.Start();
            else
            {
                _recoveryTimer.Stop();
                RecoveryService.Clear();
            }
        }

        private void RecoveryTimer_Tick(object sender, EventArgs e)
        {
            if (!_commands.IsDirty && _draggedElement == null)
            {
                _recoveryTimer.Stop();
                RecoveryService.Clear();
                return;
            }

            try
            {
                RecoveryService.Save(_project, _projectPath);
            }
            catch (Exception ex)
            {
                SetStatus("Не удалось сохранить аварийную копию: " + ex.Message);
            }
        }

        private void ElementsTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (_isRenderingTree) return;
            var item = ElementsTree.SelectedItem as TreeViewItem;
            _selectedElement = item == null ? null : item.Tag as DesignElement;
            RenderCanvasElements();
            UpdateInspector();
        }

        private void DesignCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource == DesignCanvas)
            {
                _selectedElement = null;
                RenderAllElements();
                UpdateInspector();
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
            SelectTreeElement(element);
            UpdateInspector();
            RefreshDirtyState();
            e.Handled = true;
        }

        private void Element_MouseMove(object sender, MouseEventArgs e)
        {
            if (_draggedElement == null || e.LeftButton != MouseButtonState.Pressed) return;
            var current = e.GetPosition(DesignCanvas);
            var dx = current.X - _dragStart.X;
            var dy = current.Y - _dragStart.Y;
            _draggedElement.X = Math.Max(0, Math.Min(DesignCanvas.Width - _draggedElement.Width, _elementStartX + dx));
            _draggedElement.Y = Math.Max(0, Math.Min(DesignCanvas.Height - _draggedElement.Height, _elementStartY + dy));
            var border = sender as Border;
            if (border != null)
            {
                Canvas.SetLeft(border, _draggedElement.X);
                Canvas.SetTop(border, _draggedElement.Y);
            }
            _recoveryTimer.Start();
        }

        private void Element_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            var border = sender as Border;
            if (border != null) border.ReleaseMouseCapture();

            if (_draggedElement != null &&
                (Math.Abs(_draggedElement.X - _elementStartX) > 0.1 ||
                 Math.Abs(_draggedElement.Y - _elementStartY) > 0.1))
            {
                _commands.RecordExecuted(new MoveElementCommand(
                    _draggedElement.Id, _elementStartX, _elementStartY,
                    _draggedElement.X, _draggedElement.Y));
                RefreshDirtyState();
                UpdateHistoryButtons();
            }

            _draggedElement = null;
            UpdateInspector();
            e.Handled = true;
        }

        private void RenderAllElements()
        {
            SyncCanvasSize();
            RenderCanvasElements();
            RenderElementsTree();
        }

        private void RenderCanvasElements()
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

        private void RenderElementsTree()
        {
            _isRenderingTree = true;
            ElementsTree.Items.Clear();
            foreach (var element in _project.Elements)
            {
                var item = new TreeViewItem
                {
                    Header = element.Name + "  [" + element.Type + "]",
                    Tag = element,
                    IsSelected = element == _selectedElement
                };
                ElementsTree.Items.Add(item);
            }
            _isRenderingTree = false;
        }

        private void SelectTreeElement(DesignElement element)
        {
            _isRenderingTree = true;
            foreach (TreeViewItem item in ElementsTree.Items)
                item.IsSelected = item.Tag == element;
            _isRenderingTree = false;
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
            if (element.Type == "MenuVertical" || element.Type == "MenuHorizontal")
            {
                var menu = new StackPanel
                {
                    Orientation = element.Type == "MenuHorizontal" ? Orientation.Horizontal : Orientation.Vertical,
                    Margin = new Thickness(4),
                    IsHitTestVisible = false
                };
                foreach (var menuItem in (element.Text ?? string.Empty).Split(';').Where(value => !string.IsNullOrWhiteSpace(value)))
                {
                    menu.Children.Add(new Border
                    {
                        Background = new SolidColorBrush(ParseColorSafe(element.Background, "#FF414B59")),
                        CornerRadius = new CornerRadius(3),
                        Margin = new Thickness(2),
                        Padding = new Thickness(9, 5, 9, 5),
                        Child = new TextBlock { Text = menuItem.Trim(), Foreground = foreground }
                    });
                }
                return menu;
            }
            if (element.Type == "MenuDropDown")
            {
                var combo = new ComboBox { Margin = new Thickness(5), IsHitTestVisible = false };
                foreach (var menuItem in (element.Text ?? string.Empty).Split(';').Where(value => !string.IsNullOrWhiteSpace(value)))
                    combo.Items.Add(menuItem.Trim());
                if (combo.Items.Count > 0) combo.SelectedIndex = 0;
                return combo;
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

        private void ResolveSelectedElement()
        {
            if (_selectedElement != null)
                _selectedElement = FindElement(_selectedElement.Id);
        }

        private DesignElement FindElement(string id)
        {
            return _project.Elements.FirstOrDefault(x =>
                string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        private static DesignElement CloneElement(DesignElement source)
        {
            return new DesignElement
            {
                Id = source.Id,
                Type = source.Type,
                Name = source.Name,
                Text = source.Text,
                X = source.X,
                Y = source.Y,
                Width = source.Width,
                Height = source.Height,
                Foreground = source.Foreground,
                Background = source.Background
            };
        }

        private void UpdateHistoryButtons()
        {
            UndoButton.IsEnabled = _commands.CanUndo;
            RedoButton.IsEnabled = _commands.CanRedo;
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
            var suffix = _commands != null && _commands.IsDirty ? " *" : string.Empty;
            ProjectTitleText.Text = (_project == null ? string.Empty : _project.Name) + suffix;
            Title = "Visual App Builder — " + (_project == null ? "Без проекта" : _project.Name) + suffix;
        }

        private void SetStatus(string message)
        {
            StatusText.Text = message;
        }
    }
}
