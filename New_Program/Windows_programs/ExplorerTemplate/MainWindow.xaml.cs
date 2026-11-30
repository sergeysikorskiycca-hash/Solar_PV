using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using ExplorerTemplate.WorkspaceAdmin;

namespace ExplorerTemplate;

public partial class MainWindow : Window
{
    private bool _isAdministratorMode;
    private WorkspaceAdminSettings _workspaceAdminSettings = new();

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
        var path = Path.Combine(AppContext.BaseDirectory, "WorkspaceBackground.xaml.gz.b64");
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
        AdminHistoryToolbar.Visibility = Visibility.Visible;
        AdminUndoMenuItem.Visibility = Visibility.Visible;
        AdminRedoMenuItem.Visibility = Visibility.Visible;
        AdminHistoryMenuSeparator.Visibility = Visibility.Visible;
        RefreshAdminHistoryControls();
        WorkspaceBackgroundHost.IsHitTestVisible = true;
        HomeEnergyHitTarget.Visibility = Visibility.Collapsed;
        StatusText.Text = "Режим администратора: двойной щелчок по объекту или тексту открывает редактор.";
    }

    internal void DisableWorkspaceAdminMode()
    {
        _isAdministratorMode = false;
        AdministratorMenuItem.Visibility = Visibility.Visible;
        WorkspaceSceneController.ClearHighlight();
        WorkspaceBackgroundHost.IsHitTestVisible = false;
        HomeEnergyHitTarget.Visibility = Visibility.Visible;
        ReturnToWorkspaceMenuItem.Visibility = Visibility.Collapsed;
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
        TextBlock? textBlock = WorkspaceSceneController.FindTextBlock(source);
        if (textBlock?.Tag is string textId)
        {
            WorkspaceSceneController.Highlight(textBlock);
            if (e.ClickCount >= 2)
            {
                var textWindow = new WorkspaceTextAdminWindow(this, textBlock, textId) { Owner = this };
                textWindow.ShowDialog();
            }
            else
            {
                StatusText.Text = "Выбран текстовый элемент. Двойной щелчок — редактор текста.";
            }
            e.Handled = true;
            return;
        }

        string? objectId = WorkspaceSceneController.FindObjectId(source);
        if (objectId is null)
            return;

        var descriptor = WorkspaceObjectRegistry.Find(objectId);
        WorkspaceSceneController.HighlightObject(WorkspaceBackgroundHost, objectId);
        if (e.ClickCount >= 2)
        {
            var window = new WorkspaceAdminWindow(this, objectId) { Owner = this };
            window.ShowDialog();
        }
        else
        {
            StatusText.Text = $"Выбран объект: {descriptor?.DisplayName ?? objectId}. Двойной щелчок — свойства.";
        }
        e.Handled = true;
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
}
