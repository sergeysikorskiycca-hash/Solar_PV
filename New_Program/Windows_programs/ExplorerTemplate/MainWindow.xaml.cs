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
    private readonly Dictionary<string, Point> _dragSelectionOffsets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Point> _dragSelectionPointerStarts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, UIElement> _dragSelectionElements = new(StringComparer.Ordinal);
    private bool _isMarqueeSelecting;
    private Point _marqueeStart;

    internal DependencyObject WorkspaceRoot => WorkspaceBackgroundHost;
    internal WorkspaceAdminSettings CurrentWorkspaceAdminSettings => _workspaceAdminSettings;

    public MainWindow(bool isAdministratorMode = false)
    {
        LoadWorkspaceBackground();
        InitializeComponent();
        WorkspaceBackgroundHost.LostMouseCapture += WorkspaceBackgroundHost_LostMouseCapture;
        StatusText.Text = UpdaterService.StorageModeMessage;
        _workspaceAdminSettings = WorkspaceAdminStore.Load();
        WorkspaceInspector.Initialize(this, _workspaceAdminSettings);
        WorkspaceAdminStore.HistoryChanged += WorkspaceAdminStore_HistoryChanged;
        WorkspaceSceneController.Apply(WorkspaceBackgroundHost, _workspaceAdminSettings);
        RefreshAdminHistoryControls();
        WorkspaceBackgroundHost.Loaded += (_, _) =>
        {
            WorkspaceSceneController.Apply(WorkspaceBackgroundHost, _workspaceAdminSettings);
            WorkspaceInspector.Refresh(_workspaceAdminSettings);
        };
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
        WorkspaceInspector.Visibility = Visibility.Visible;
        ProjectTree.Visibility = Visibility.Collapsed;
        AdminUndoMenuItem.Visibility = Visibility.Visible;
        AdminRedoMenuItem.Visibility = Visibility.Visible;
        AdminHistoryMenuSeparator.Visibility = Visibility.Visible;
        RefreshAdminHistoryControls();
        WorkspaceBackgroundHost.IsHitTestVisible = true;
        HomeEnergyHitTarget.Visibility = Visibility.Collapsed;
        StatusText.Text = "Режим администратора: выберите объект — его свойства появятся слева. Ctrl+щелчок выделяет несколько частей; закреплённые объекты не перемещаются.";
    }

    internal void DisableWorkspaceAdminMode()
    {
        CancelDrag();
        _isAdministratorMode = false;
        AdministratorMenuItem.Visibility = Visibility.Visible;
        WorkspaceSceneController.ClearHighlight();
        WorkspaceInspector.Visibility = Visibility.Collapsed;
        ProjectTree.Visibility = Visibility.Visible;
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
        WorkspaceInspector.Refresh(_workspaceAdminSettings);
    }

    internal bool IsWorkspaceItemLocked(string id) => WorkspaceInspector.IsLocked(id);

    internal bool IsWorkspaceItemInheritedLocked(string id) => WorkspaceInspector.IsInheritedLocked(id);

    private void WorkspaceBackground_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_isAdministratorMode) return;
        DependencyObject? source = e.OriginalSource as DependencyObject;
        bool additive = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;

        bool selectParentGroup = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
        TextBlock? textBlock = selectParentGroup ? null : WorkspaceSceneController.FindTextBlock(source);
        if (textBlock?.Tag is string textId)
        {
            if (additive)
            {
                WorkspaceInspector.SelectSceneItem(textId, true);
                e.Handled = true;
                return;
            }
            if (!WorkspaceInspector.IsSceneItemSelected(textId))
                WorkspaceInspector.SelectSceneItem(textId, false);
            WorkspaceSceneController.Highlight(textBlock);
            var textMembers = WorkspaceInspector.GetSelectedDragMemberIds();
            if (textMembers.Count == 0) textMembers = WorkspaceInspector.GetDragMemberIds(textId);
            if (WorkspaceInspector.IsSelectionLocked(textMembers))
            {
                StatusText.Text = "Перемещение заблокировано локальным закреплением или одной из родительских групп. Проверьте состояние в левой панели.";
                e.Handled = true; return;
            }
            BeginDragMembers(textMembers, e);
            StatusText.Text = "Выбран текстовый элемент. Его свойства доступны слева.";
            e.Handled = true; return;
        }

        WorkspaceSceneElement? sceneElement = selectParentGroup ? null : WorkspaceSceneController.FindEditableElement(source, WorkspaceBackgroundHost);
        if (sceneElement?.GroupId == "scene" && !additive)
            sceneElement = null;
        if (sceneElement is not null)
        {
            if (additive)
            {
                WorkspaceInspector.SelectSceneItem(sceneElement.Id, true);
                e.Handled = true;
                return;
            }
            if (!WorkspaceInspector.IsSceneItemSelected(sceneElement.Id))
                WorkspaceInspector.SelectSceneItem(sceneElement.Id, false);
            WorkspaceSceneController.Highlight(sceneElement.Element);
            var shapeMembers = WorkspaceInspector.GetSelectedDragMemberIds();
            if (shapeMembers.Count == 0) shapeMembers = WorkspaceInspector.GetDragMemberIds(sceneElement.Id);
            if (WorkspaceInspector.IsSelectionLocked(shapeMembers))
            {
                StatusText.Text = "Перемещение заблокировано локальным закреплением или одной из родительских групп. Проверьте состояние в левой панели.";
                e.Handled = true; return;
            }
            BeginDragMembers(shapeMembers, e);
            StatusText.Text = $"Выбран элемент: {sceneElement.DisplayName}. Свойства доступны слева.";
            e.Handled = true; return;
        }

        string? objectId = WorkspaceSceneController.FindObjectId(source);
        if (objectId == "scene")
            objectId = null;
        if (objectId is not null)
        {
            WorkspaceInspector.SelectSceneItem(objectId, additive);
            WorkspaceSceneController.HighlightObject(WorkspaceBackgroundHost, objectId);
            if (!additive && !WorkspaceInspector.IsLocked(objectId))
            {
                Canvas? objectCanvas = WorkspaceSceneController.FindObjectCanvas(source);
                if (objectCanvas is not null) BeginDrag(objectCanvas, null, objectId, null, e);
            }
            else if (!additive)
                StatusText.Text = "Объект закреплён. Снимите закрепление в левой панели свойств.";
            e.Handled = true; return;
        }

        if (additive) return;
        WorkspaceInspector.SelectSceneItems(Array.Empty<string>(), false);
        _isMarqueeSelecting = true;
        _marqueeStart = e.GetPosition(WorkspaceBackgroundHost);
        SelectionMarquee.Visibility = Visibility.Visible;
        Canvas.SetLeft(SelectionMarquee, _marqueeStart.X);
        Canvas.SetTop(SelectionMarquee, _marqueeStart.Y);
        SelectionMarquee.Width = 0;
        SelectionMarquee.Height = 0;
        Mouse.Capture(WorkspaceBackgroundHost, CaptureMode.Element);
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
        if (!Mouse.Capture(element, CaptureMode.Element))
            CancelDrag();
    }

    private void BeginDragMembers(IReadOnlyList<string> memberIds, MouseButtonEventArgs e)
    {
        if (memberIds.Count == 0) return;
        CancelDrag();
        _dragSelectionOffsets.Clear();
        _dragSelectionPointerStarts.Clear();
        _dragSelectionElements.Clear();
        _dragCoordinateRoot = WorkspaceBackgroundHost;
        _dragElement = WorkspaceBackgroundHost;
        _dragStartPointer = e.GetPosition(WorkspaceBackgroundHost);

        foreach (string id in memberIds.Distinct(StringComparer.Ordinal))
        {
            UIElement? memberElement = null;
            if (id.StartsWith("workspace-text:", StringComparison.Ordinal))
            {
                _workspaceAdminSettings.Texts.TryGetValue(id, out WorkspaceTextSettings? layout);
                _dragSelectionOffsets[id] = new Point(layout?.OffsetX ?? 0, layout?.OffsetY ?? 0);
                memberElement = WorkspaceSceneController.GetEditableTextElements(WorkspaceBackgroundHost)
                    .FirstOrDefault(x => x.Id == id)?.Element;
            }
            else if (id.StartsWith("element:", StringComparison.Ordinal))
            {
                _workspaceAdminSettings.Elements.TryGetValue(id, out WorkspaceElementLayout? layout);
                _dragSelectionOffsets[id] = new Point(layout?.OffsetX ?? 0, layout?.OffsetY ?? 0);
                memberElement = WorkspaceSceneController.GetEditableElements(WorkspaceBackgroundHost)
                    .FirstOrDefault(x => x.Id == id)?.Element;
            }

            if (memberElement is not null)
                _dragSelectionElements[id] = memberElement;
        }

        if (_dragSelectionElements.Count == 0)
        {
            _dragElement = null;
            _dragCoordinateRoot = null;
            _dragSelectionOffsets.Clear();
            return;
        }

        _dragMoved = false;
        if (!Mouse.Capture(WorkspaceBackgroundHost, CaptureMode.Element))
            CancelDrag();
    }

    private void WorkspaceBackground_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_isMarqueeSelecting && e.LeftButton == MouseButtonState.Pressed)
        {
            Point current = e.GetPosition(WorkspaceBackgroundHost);
            double left = Math.Min(current.X, _marqueeStart.X);
            double top = Math.Min(current.Y, _marqueeStart.Y);
            SelectionMarquee.Width = Math.Abs(current.X - _marqueeStart.X);
            SelectionMarquee.Height = Math.Abs(current.Y - _marqueeStart.Y);
            Canvas.SetLeft(SelectionMarquee, left);
            Canvas.SetTop(SelectionMarquee, top);
            return;
        }

        if (_dragSelectionOffsets.Count > 0 && _dragCoordinateRoot is not null &&
            e.LeftButton == MouseButtonState.Pressed)
        {
            Point currentScene = e.GetPosition(WorkspaceBackgroundHost);
            Vector sceneMovement = currentScene - _dragStartPointer;
            if (!_dragMoved && Math.Abs(sceneMovement.X) < 2 && Math.Abs(sceneMovement.Y) < 2)
                return;

            _dragMoved = true;
            foreach (var item in _dragSelectionOffsets)
            {
                if (!_dragSelectionElements.TryGetValue(item.Key, out UIElement? memberElement))
                    continue;

                Vector delta = GetDragDeltaInParent(memberElement, _dragStartPointer, currentScene);
                double x = item.Value.X + delta.X;
                double y = item.Value.Y + delta.Y;
                if (item.Key.StartsWith("workspace-text:", StringComparison.Ordinal))
                {
                    if (!_workspaceAdminSettings.Texts.TryGetValue(item.Key, out WorkspaceTextSettings? layout))
                        _workspaceAdminSettings.Texts[item.Key] = layout = new WorkspaceTextSettings { IsLocked = null };
                    layout.OffsetX = x;
                    layout.OffsetY = y;
                    WorkspaceSceneController.ApplyTextLayout((TextBlock)memberElement, layout);
                }
                else
                {
                    if (!_workspaceAdminSettings.Elements.TryGetValue(item.Key, out WorkspaceElementLayout? layout))
                        _workspaceAdminSettings.Elements[item.Key] = layout = new WorkspaceElementLayout { IsLocked = null };
                    layout.OffsetX = x;
                    layout.OffsetY = y;
                    if (memberElement is Shape shape)
                        WorkspaceSceneController.ApplyElementLayout(shape, layout);
                }
            }
            return;
        }

        if (_dragElement is null || _dragCoordinateRoot is null || e.LeftButton != MouseButtonState.Pressed)
            return;

        Point pointer = e.GetPosition(_dragCoordinateRoot);
        Vector movement = pointer - _dragStartPointer;
        if (!_dragMoved && Math.Abs(movement.X) < 2 && Math.Abs(movement.Y) < 2) return;
        _dragMoved = true;
        double offsetX = _dragStartX + movement.X, offsetY = _dragStartY + movement.Y;
        if (_dragTextId is not null)
        {
            if (!_workspaceAdminSettings.Texts.TryGetValue(_dragTextId, out WorkspaceTextSettings? settings))
                _workspaceAdminSettings.Texts[_dragTextId] = settings = new WorkspaceTextSettings { IsLocked = null };
            settings.OffsetX = offsetX; settings.OffsetY = offsetY;
            WorkspaceSceneController.ApplyTextLayout((TextBlock)_dragElement, settings);
        }
        else if (_dragElementId is not null)
        {
            if (!_workspaceAdminSettings.Elements.TryGetValue(_dragElementId, out WorkspaceElementLayout? layout))
                _workspaceAdminSettings.Elements[_dragElementId] = layout = new WorkspaceElementLayout { IsLocked = null };
            layout.OffsetX = offsetX; layout.OffsetY = offsetY;
            if (_dragElement is Shape shape) WorkspaceSceneController.ApplyElementLayout(shape, layout);
        }
        else if (_dragObjectId is not null)
        {
            if (!_workspaceAdminSettings.Objects.TryGetValue(_dragObjectId, out WorkspaceObjectLayout? layout))
                _workspaceAdminSettings.Objects[_dragObjectId] = layout = new WorkspaceObjectLayout();
            layout.OffsetX = offsetX; layout.OffsetY = offsetY;
            WorkspaceSceneController.ApplyObjectLayout((Canvas)_dragElement, layout);
        }
    }

    private Vector GetDragDeltaInParent(UIElement element, Point startScene, Point currentScene)
    {
        try
        {
            if (VisualTreeHelper.GetParent(element) is not Visual parent)
                return currentScene - startScene;
            GeneralTransform parentToScene = parent.TransformToAncestor(WorkspaceBackgroundHost);
            GeneralTransform? sceneToParent = parentToScene.Inverse;
            if (sceneToParent is null)
                return currentScene - startScene;
            return sceneToParent.Transform(currentScene) - sceneToParent.Transform(startScene);
        }
        catch (InvalidOperationException)
        {
            return currentScene - startScene;
        }
    }

    private void WorkspaceBackgroundHost_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_dragElement is not null || _isMarqueeSelecting)
            CancelDrag();
    }

    private void WorkspaceBackground_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isMarqueeSelecting)
        {
            Point current = e.GetPosition(WorkspaceBackgroundHost);
            var selection = new Rect(_marqueeStart, current);
            _isMarqueeSelecting = false;
            SelectionMarquee.Visibility = Visibility.Collapsed;
            Mouse.Capture(null);
            if (selection.Width > 3 && selection.Height > 3)
            {
                var ids = new List<string>();
                foreach (var item in WorkspaceSceneController.GetEditableElements(WorkspaceBackgroundHost).Where(x => x.GroupId != "scene"))
                {
                    try
                    {
                        Rect bounds = item.Element.TransformToAncestor(WorkspaceBackgroundHost)
                            .TransformBounds(new Rect(item.Element.RenderSize));
                        if (selection.IntersectsWith(bounds)) ids.Add(item.Id);
                    }
                    catch (InvalidOperationException) { }
                }
                foreach (var item in WorkspaceSceneController.GetEditableTextElements(WorkspaceBackgroundHost).Where(x => x.GroupId != "scene"))
                {
                    try
                    {
                        Rect bounds = item.Element.TransformToAncestor(WorkspaceBackgroundHost)
                            .TransformBounds(new Rect(item.Element.RenderSize));
                        if (selection.IntersectsWith(bounds)) ids.Add(item.Id);
                    }
                    catch (InvalidOperationException) { }
                }
                WorkspaceInspector.SelectSceneItems(ids, (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control);
                StatusText.Text = $"Выделено элементов: {ids.Count}.";
            }
            e.Handled = true;
            return;
        }

        if (_dragElement is null) return;
        bool moved = _dragMoved;
        string? draggedMemberId = _dragSelectionOffsets.Keys.FirstOrDefault();
        bool multi = _dragSelectionOffsets.Count > 1;
        string? movedObjectId = _dragObjectId, movedTextId = _dragTextId, movedElementId = _dragElementId;
        _dragElement = null; _dragCoordinateRoot = null;
        _dragObjectId = null; _dragTextId = null; _dragElementId = null;
        _dragSelectionOffsets.Clear();
        _dragSelectionPointerStarts.Clear();
        _dragSelectionElements.Clear();
        _dragMoved = false;
        Mouse.Capture(null);
        if (!moved) return;
        try
        {
            WorkspaceAdminStore.Save(_workspaceAdminSettings);
            string targetName = multi ? "Группа элементов" :
                draggedMemberId?.StartsWith("workspace-text:", StringComparison.Ordinal) == true
                    ? "Текстовый элемент"
                    : draggedMemberId?.StartsWith("element:", StringComparison.Ordinal) == true
                        ? WorkspaceSceneController.GetEditableElements(WorkspaceBackgroundHost)
                            .FirstOrDefault(x => x.Id == draggedMemberId)?.DisplayName ?? "Графический элемент"
                        : movedTextId is not null
                            ? "Текстовый элемент"
                            : movedElementId is not null
                                ? WorkspaceSceneController.GetEditableElements(WorkspaceBackgroundHost).FirstOrDefault(x => x.Id == movedElementId)?.DisplayName ?? "Графический элемент"
                                : WorkspaceObjectRegistry.Find(movedObjectId)?.DisplayName ?? "Объект";
            StatusText.Text = $"{targetName}: новое положение сохранено. Действие можно отменить.";
        }
        catch (Exception ex)
        {
            _workspaceAdminSettings = WorkspaceAdminStore.Load();
            WorkspaceSceneController.Apply(WorkspaceBackgroundHost, _workspaceAdminSettings);
            WorkspaceInspector.Refresh(_workspaceAdminSettings);
            StatusText.Text = $"Не удалось сохранить положение: {ex.Message}";
        }
        WorkspaceInspector.Refresh(_workspaceAdminSettings);
        RefreshAdminHistoryControls();
    }

    private void CancelDrag()
    {
        bool restoreSavedState = _dragElement is not null && _dragMoved;
        bool hadInteraction = _dragElement is not null || _isMarqueeSelecting;

        _dragElement = null;
        _dragCoordinateRoot = null;
        _dragObjectId = null;
        _dragTextId = null;
        _dragElementId = null;
        _dragMoved = false;
        _dragSelectionOffsets.Clear();
        _dragSelectionPointerStarts.Clear();
        _dragSelectionElements.Clear();
        if (_isMarqueeSelecting)
        {
            _isMarqueeSelecting = false;
            SelectionMarquee.Visibility = Visibility.Collapsed;
        }

        if (hadInteraction && Mouse.Captured is UIElement)
            Mouse.Capture(null);

        if (restoreSavedState)
        {
            try
            {
                _workspaceAdminSettings = WorkspaceAdminStore.Load();
                WorkspaceSceneController.Apply(WorkspaceBackgroundHost, _workspaceAdminSettings);
                WorkspaceInspector.Refresh(_workspaceAdminSettings);
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Не удалось восстановить исходное положение после отмены перемещения: {ex.Message}";
            }
        }
    }


    private void ProjectTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is not TreeViewItem item) return;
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
            WorkspaceInspector.Refresh(_workspaceAdminSettings);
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
            WorkspaceInspector.Refresh(_workspaceAdminSettings);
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
