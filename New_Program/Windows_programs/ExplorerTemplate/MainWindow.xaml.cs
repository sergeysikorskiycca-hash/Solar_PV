using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using ExplorerTemplate.WorkspaceAdmin;

namespace ExplorerTemplate;

public partial class MainWindow : Window
{
    private bool _isAdministratorMode;
    private WorkspaceAdminSettings _workspaceAdminSettings = new();

    private UIElement? _dragElement;
    private IInputElement? _dragCoordinateRoot;
    private string? _dragObjectId;
    private string? _dragTextId;
    private string? _dragElementId;
    private Point _dragStartPointer;
    private double _dragStartX;
    private double _dragStartY;
    private bool _dragMoved;

    internal DependencyObject WorkspaceRoot => WorkspaceBackgroundHost;

    public MainWindow(bool isAdministratorMode = false)
    {
        LoadWorkspaceBackground();
        InitializeComponent();
        StatusText.Text = UpdaterService.StorageModeMessage;
        _workspaceAdminSettings = WorkspaceAdminStore.Load();
        WorkspaceAdminStore.HistoryChanged += WorkspaceAdminStore_HistoryChanged;
        WorkspaceSceneController.Apply(WorkspaceBackgroundHost, _workspaceAdminSettings);
        RefreshAdminHistoryControls();
        WorkspaceBackgroundHost.Loaded += (_, _) => WorkspaceSceneController.Apply(WorkspaceBackgroundHost, _workspaceAdminSettings);
        if (isAdministratorMode)
            EnableWorkspaceAdminMode();
    }

    private void LoadWorkspaceBackground()
    {
        var path = System.IO.Path.Combine(AppContext.BaseDirectory, "WorkspaceBackground.xaml.gz.b64");
        var encoded = File.ReadAllText(path);
        using var compressed = new MemoryStream(Convert.FromBase64String(encoded));
        using var gzip = new GZipStream(compressed, CompressionMode.Decompress, leaveOpen: false);
        using var reader = new StreamReader(gzip);
        var dictionary = (ResourceDictionary)XamlReader.Parse(reader.ReadToEnd());
        Resources.MergedDictionaries.Add(dictionary);
    }

    internal void EnableWorkspaceAdminMode()
    {
        _isAdministratorMode = true;
        AdministratorMenuItem.Visibility = Visibility.Collapsed;
        AdminModeSeparator.Visibility = Visibility.Visible;
        ReturnToWorkspaceMenuItem.Visibility = Visibility.Visible;
        ForgetAdminPasswordMenuItem.Visibility = Visibility.Visible;
        ChangeAdminPasswordMenuItem.Visibility = Visibility.Visible;
        AdminHistoryToolbar.Visibility = Visibility.Visible;
        AdminUndoMenuItem.Visibility = Visibility.Visible;
        AdminRedoMenuItem.Visibility = Visibility.Visible;
        AdminHistoryMenuSeparator.Visibility = Visibility.Visible;
        RefreshAdminHistoryControls();
        WorkspaceBackgroundHost.IsHitTestVisible = true;
        HomeEnergyHitTarget.Visibility = Visibility.Collapsed;
        StatusText.Text = "Режим администратора: перетаскивайте элементы ЛКМ; двойной щелчок — размер и свойства. Shift+щелчок выбирает родительскую группу.";
    }

    internal void DisableWorkspaceAdminMode()
    {
        CancelDrag();
        _isAdministratorMode = false;
        AdministratorMenuItem.Visibility = Visibility.Visible;
        WorkspaceSceneController.ClearHighlight();
        WorkspaceBackgroundHost.IsHitTestVisible = false;
        HomeEnergyHitTarget.Visibility = Visibility.Visible;
        ReturnToWorkspaceMenuItem.Visibility = Visibility.Collapsed;
        ForgetAdminPasswordMenuItem.Visibility = Visibility.Collapsed;
        ChangeAdminPasswordMenuItem.Visibility = Visibility.Collapsed;
        AdminModeSeparator.Visibility = Visibility.Collapsed;
        AdminHistoryToolbar.Visibility = Visibility.Collapsed;
        AdminUndoMenuItem.Visibility = Visibility.Collapsed;
        AdminRedoMenuItem.Visibility = Visibility.Collapsed;
        AdminHistoryMenuSeparator.Visibility = Visibility.Collapsed;
        StatusText.Text = "Режим администратора выключен. Рабочая программа готова.";
    }

    internal void ApplyWorkspaceAdminSettings(WorkspaceAdminSettings settings)
    {
        _workspaceAdminSettings = settings;
        WorkspaceSceneController.Apply(WorkspaceBackgroundHost, _workspaceAdminSettings);
    }

    private void WorkspaceBackground_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_isAdministratorMode)
            return;

        DependencyObject? source = e.OriginalSource as DependencyObject;
        bool selectParentGroup = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
        TextBlock? textBlock = selectParentGroup ? null : WorkspaceSceneController.FindTextBlock(source);
        if (textBlock?.Tag is string textId)
        {
            WorkspaceSceneController.Highlight(textBlock);
            if (e.ClickCount >= 2)
            {
                var textWindow = new WorkspaceTextAdminWindow(this, textBlock, textId) { Owner = this };
                textWindow.ShowDialog();
                e.Handled = true;
                return;
            }

            if (_workspaceAdminSettings.Texts.TryGetValue(textId, out WorkspaceTextSettings? textSettings) &&
                textSettings?.IsLocked == true)
            {
                StatusText.Text = "Текстовый элемент закреплён. Откройте редактор двойным щелчком, чтобы снять закрепление.";
                e.Handled = true;
                return;
            }

            string? parentObjectId = WorkspaceSceneController.FindObjectId(source);
            if (parentObjectId is not null &&
                _workspaceAdminSettings.Objects.TryGetValue(parentObjectId, out WorkspaceObjectLayout? parentLayout) &&
                parentLayout?.IsLocked == true)
            {
                StatusText.Text = "Родительский объект закреплён. Снимите закрепление в редакторе объекта.";
                e.Handled = true;
                return;
            }

            BeginDrag(textBlock, textId, null, null, e);
            StatusText.Text = "Выбран текстовый элемент. Перетащите его ЛКМ; двойной щелчок — свойства.";
            e.Handled = true;
            return;
        }

        WorkspaceSceneElement? sceneElement = selectParentGroup
            ? null
            : WorkspaceSceneController.FindEditableElement(source, WorkspaceBackgroundHost);
        if (sceneElement is not null)
        {
            WorkspaceSceneController.Highlight(sceneElement.Element);
            if (e.ClickCount >= 2)
            {
                var elementWindow = new WorkspaceAdminWindow(this, sceneElement.Id) { Owner = this };
                elementWindow.ShowDialog();
                e.Handled = true;
                return;
            }

            if (_workspaceAdminSettings.Objects.TryGetValue(sceneElement.GroupId, out WorkspaceObjectLayout? parentLayout) &&
                parentLayout?.IsLocked == true)
            {
                StatusText.Text = "Родительская группа закреплена. Снимите закрепление в её редакторе.";
                e.Handled = true;
                return;
            }

            if (_workspaceAdminSettings.Elements.TryGetValue(sceneElement.Id, out WorkspaceElementLayout? elementLayout) &&
                elementLayout?.IsLocked == true)
            {
                StatusText.Text = "Элемент закреплён. Откройте его редактор двойным щелчком, чтобы снять закрепление.";
                e.Handled = true;
                return;
            }

            BeginDrag(sceneElement.Element, null, null, sceneElement.Id, e);
            StatusText.Text = $"Выбран элемент: {sceneElement.DisplayName}. Перетащите ЛКМ; двойной щелчок — размер и свойства.";
            e.Handled = true;
            return;
        }

        string? objectId = WorkspaceSceneController.FindObjectId(source);
        if (objectId is null)
            return;

        Canvas? objectCanvas = WorkspaceSceneController.FindObjectCanvas(source);
        if (objectCanvas is null)
            return;

        var descriptor = WorkspaceObjectRegistry.Find(objectId);
        WorkspaceSceneController.HighlightObject(WorkspaceBackgroundHost, objectId);
        if (e.ClickCount >= 2)
        {
            var window = new WorkspaceAdminWindow(this, objectId) { Owner = this };
            window.ShowDialog();
            e.Handled = true;
            return;
        }

        if (_workspaceAdminSettings.Objects.TryGetValue(objectId, out WorkspaceObjectLayout? objectSettings) &&
            objectSettings?.IsLocked == true)
        {
            StatusText.Text = $"Объект «{descriptor?.DisplayName ?? objectId}» закреплён. Откройте редактор двойным щелчком, чтобы снять закрепление.";
            e.Handled = true;
            return;
        }

        BeginDrag(objectCanvas, null, objectId, null, e);
        StatusText.Text = $"Выбран объект: {descriptor?.DisplayName ?? objectId}. Перетащите его ЛКМ; двойной щелчок — свойства.";
        e.Handled = true;
    }

    private void BeginDrag(UIElement element, string? textId, string? objectId, string? elementId, MouseButtonEventArgs e)
    {
        CancelDrag();
        DependencyObject? parent = VisualTreeHelper.GetParent(element);
        _dragCoordinateRoot = parent as IInputElement ?? WorkspaceBackgroundHost;
        _dragElement = element;
        _dragTextId = textId;
        _dragObjectId = objectId;
        _dragElementId = elementId;
        _dragStartPointer = e.GetPosition(_dragCoordinateRoot);

        if (textId is not null)
        {
            _workspaceAdminSettings.Texts.TryGetValue(textId, out WorkspaceTextSettings? settings);
            _dragStartX = settings?.OffsetX ?? 0;
            _dragStartY = settings?.OffsetY ?? 0;
        }
        else if (elementId is not null)
        {
            _workspaceAdminSettings.Elements.TryGetValue(elementId, out WorkspaceElementLayout? settings);
            _dragStartX = settings?.OffsetX ?? 0;
            _dragStartY = settings?.OffsetY ?? 0;
        }
        else if (objectId is not null)
        {
            _workspaceAdminSettings.Objects.TryGetValue(objectId, out WorkspaceObjectLayout? settings);
            _dragStartX = settings?.OffsetX ?? 0;
            _dragStartY = settings?.OffsetY ?? 0;
        }

        _dragMoved = false;
        Mouse.Capture(element, CaptureMode.Element);
    }

    private void WorkspaceBackground_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragElement is null || _dragCoordinateRoot is null || e.LeftButton != MouseButtonState.Pressed)
            return;

        Point current = e.GetPosition(_dragCoordinateRoot);
        Vector delta = current - _dragStartPointer;
        if (!_dragMoved && Math.Abs(delta.X) < 2 && Math.Abs(delta.Y) < 2)
            return;

        _dragMoved = true;
        double offsetX = _dragStartX + delta.X;
        double offsetY = _dragStartY + delta.Y;

        if (_dragTextId is not null)
        {
            if (!_workspaceAdminSettings.Texts.TryGetValue(_dragTextId, out WorkspaceTextSettings? settings))
            {
                settings = new WorkspaceTextSettings();
                _workspaceAdminSettings.Texts[_dragTextId] = settings;
            }
            settings.OffsetX = offsetX;
            settings.OffsetY = offsetY;
            WorkspaceSceneController.ApplyTextLayout((TextBlock)_dragElement, settings);
        }
        else if (_dragElementId is not null)
        {
            if (!_workspaceAdminSettings.Elements.TryGetValue(_dragElementId, out WorkspaceElementLayout? layout))
            {
                layout = new WorkspaceElementLayout();
                _workspaceAdminSettings.Elements[_dragElementId] = layout;
            }
            layout.OffsetX = offsetX;
            layout.OffsetY = offsetY;
            if (_dragElement is Shape shape)
                WorkspaceSceneController.ApplyElementLayout(shape, layout);
        }
        else if (_dragObjectId is not null)
        {
            if (!_workspaceAdminSettings.Objects.TryGetValue(_dragObjectId, out WorkspaceObjectLayout? layout))
            {
                layout = new WorkspaceObjectLayout();
                _workspaceAdminSettings.Objects[_dragObjectId] = layout;
            }
            layout.OffsetX = offsetX;
            layout.OffsetY = offsetY;
            WorkspaceSceneController.ApplyObjectLayout((Canvas)_dragElement, layout);
        }
    }

    private void WorkspaceBackground_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragElement is null)
            return;

        bool moved = _dragMoved;
        string? movedObjectId = _dragObjectId;
        string? movedTextId = _dragTextId;
        string? movedElementId = _dragElementId;
        _dragElement = null;
        _dragCoordinateRoot = null;
        _dragObjectId = null;
        _dragTextId = null;
        _dragElementId = null;
        _dragMoved = false;
        Mouse.Capture(null);

        if (!moved)
            return;

        try
        {
            WorkspaceAdminStore.Save(_workspaceAdminSettings);
            string targetName = movedTextId is not null
                ? "Текстовый элемент"
                : movedElementId is not null
                    ? WorkspaceSceneController.GetEditableElements(WorkspaceBackgroundHost)
                        .FirstOrDefault(x => x.Id == movedElementId)?.DisplayName ?? "Графический элемент"
                    : WorkspaceObjectRegistry.Find(movedObjectId)?.DisplayName ?? "Объект";
            StatusText.Text = $"{targetName}: новое положение сохранено. Действие можно отменить.";
        }
        catch (Exception ex)
        {
            _workspaceAdminSettings = WorkspaceAdminStore.Load();
            WorkspaceSceneController.Apply(WorkspaceBackgroundHost, _workspaceAdminSettings);
            StatusText.Text = $"Не удалось сохранить положение: {ex.Message}";
        }
        RefreshAdminHistoryControls();
    }

    private void CancelDrag()
    {
        if (_dragElement is null)
            return;

        _dragElement = null;
        _dragCoordinateRoot = null;
        _dragObjectId = null;
        _dragTextId = null;
        _dragElementId = null;
        _dragMoved = false;
        if (Mouse.Captured is UIElement)
            Mouse.Capture(null);
    }

    private void ProjectTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is not TreeViewItem item)
            return;
        string path = item.Tag?.ToString() ?? item.Header?.ToString() ?? "Проект";
        AddressBox.Text = path;
        StatusText.Text = $"Открыт раздел: {item.Header}";
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _workspaceAdminSettings = WorkspaceAdminStore.Undo();
            WorkspaceSceneController.Apply(WorkspaceBackgroundHost, _workspaceAdminSettings);
            StatusText.Text = "Последнее изменение отменено.";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
        RefreshAdminHistoryControls();
    }

    private void Redo_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _workspaceAdminSettings = WorkspaceAdminStore.Redo();
            WorkspaceSceneController.Apply(WorkspaceBackgroundHost, _workspaceAdminSettings);
            StatusText.Text = "Отменённое изменение восстановлено.";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
        RefreshAdminHistoryControls();
    }

    private void WorkspaceAdminStore_HistoryChanged(object? sender, EventArgs e) =>
        RefreshAdminHistoryControls();

    private void RefreshAdminHistoryControls()
    {
        bool canUndo = WorkspaceAdminStore.CanUndo;
        bool canRedo = WorkspaceAdminStore.CanRedo;
        AdminUndoButton.IsEnabled = canUndo;
        AdminRedoButton.IsEnabled = canRedo;
        AdminUndoMenuItem.IsEnabled = canUndo;
        AdminRedoMenuItem.IsEnabled = canRedo;
    }

    private void HomeEnergy_Click(object sender, RoutedEventArgs e)
    {
        var window = new HomeEnergy.Views.HomeEnergyWindow(_isAdministratorMode) { Owner = this };
        window.ShowDialog();
    }

    private void Updates_Click(object sender, RoutedEventArgs e)
    {
        var window = new UpdateWindow { Owner = this };
        window.ShowDialog();
    }

    private void Administrator_Click(object sender, RoutedEventArgs e)
    {
        if (_isAdministratorMode)
        {
            DisableWorkspaceAdminMode();
            return;
        }

        var window = new AdminLoginWindow { Owner = this };
        window.ShowDialog();
    }

    private void ReturnToWorkspace_Click(object sender, RoutedEventArgs e) =>
        DisableWorkspaceAdminMode();

    private void ForgetAdminPassword_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            AdminCredentialsStore.ClearRememberedPassword();
            StatusText.Text = "Сохранённый пароль удалён. Действующий пароль администратора не изменён.";
            MessageBox.Show(
                "Сохранённый пароль удалён. Действующий пароль администратора продолжает работать. " +
                "При следующем входе пароль нужно будет ввести вручную.",
                "Пароль забыт", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Не удалось удалить сохранённый пароль." + Environment.NewLine + Environment.NewLine + ex.Message,
                "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ChangeAdminPassword_Click(object sender, RoutedEventArgs e)
    {
        if (!_isAdministratorMode)
            return;

        var window = new AdminAccountSettingsWindow { Owner = this };
        window.ShowDialog();
    }
}
