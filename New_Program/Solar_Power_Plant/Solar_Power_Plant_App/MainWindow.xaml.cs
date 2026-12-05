using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;
using Svg.Skia;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SolarPowerPlant;

public partial class MainWindow : Window
{
    private const float SceneWidth = 1409f;
    private const float SceneHeight = 905f;
    private readonly List<SceneObjectState> _sceneObjects = [];
    private readonly Dictionary<string, string> _objectNames = new(StringComparer.Ordinal);
    private ObjectTrashService? _objectTrash;
    private string _projectRoot = string.Empty;
    private string _namesFilePath = string.Empty;
    private SKColor _canvasBackground;
    private SKColor _selectionShadow;
    private SceneObjectState? _selectedObject;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
        Closed += (_, _) => DisposeScene();
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _projectRoot = FindProjectRoot();
            var appBase = AppContext.BaseDirectory;
            _objectTrash = new ObjectTrashService(_projectRoot, UpdaterService.DataDirectory);
            _namesFilePath = Path.Combine(UpdaterService.DataDirectory, "object-names.json");
            LoadObjectNames();

            var layers = SceneComposer.BuildLayers(_projectRoot, appBase);
            LoadSelectionShadowColor(Path.Combine(appBase, "themes", "workspace", "colors.json"));
            LoadSceneLayers(layers);
            BuildObjectTree();

            SceneCanvas.InvalidateVisual();
            StatusText.Text = $"Готово  |  Объектов сцены: {_sceneObjects.Count}  |  Щёлкните по объекту, чтобы выделить его";
            UpdaterService.ConfirmSuccessfulStartup();
        }
        catch (Exception exception)
        {
            StatusText.Text = "Ошибка загрузки энергетической схемы";
            MessageBox.Show(
                exception.Message + Environment.NewLine + Environment.NewLine +
                "Сцена не загружена. Программа будет закрыта, чтобы не оставлять пустое рабочее окно.",
                "Solar Power Plant",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Close();
        }
    }

    private void LoadSceneLayers(IEnumerable<SceneLayer> layers)
    {
        DisposeScene();
        foreach (var layer in layers.Where(item => _objectTrash?.IsUnavailable(item.Id) != true))
        {
            var svg = new SKSvg();
            try
            {
                using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(layer.SvgText));
                var picture = svg.Load(stream);
                if (picture is null || picture.CullRect.Width <= 0 || picture.CullRect.Height <= 0)
                    throw new InvalidDataException($"Не удалось подготовить SVG-объект: {layer.RelativePath}");

                var displayName = _objectNames.TryGetValue(layer.Id, out var savedName) && !string.IsNullOrWhiteSpace(savedName)
                    ? savedName
                    : layer.DisplayName;

                _sceneObjects.Add(new SceneObjectState(
                    layer.Id, layer.RelativePath, displayName,
                    layer.Selectable, layer.HitBounds, svg, picture));
            }
            catch
            {
                svg.Dispose();
                throw;
            }
        }
    }

    private void BuildObjectTree()
    {
        ObjectTree.Items.Clear();
        foreach (var sceneObject in _sceneObjects.Where(item => item.Selectable))
        {
            var treeItem = new TreeViewItem
            {
                Header = sceneObject.DisplayName,
                Tag = sceneObject,
                IsSelected = false
            };
            sceneObject.TreeItem = treeItem;
            ObjectTree.Items.Add(treeItem);
        }
        SelectObject(null);
    }

    private void LoadObjectNames()
    {
        _objectNames.Clear();
        if (!File.Exists(_namesFilePath))
            return;

        using var document = JsonDocument.Parse(File.ReadAllText(_namesFilePath));
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Файл Data/object-names.json повреждён: ожидался JSON-объект.");

        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.String)
                throw new InvalidDataException($"Название объекта {property.Name} в Data/object-names.json должно быть текстом.");
            var value = property.Value.GetString()?.Trim();
            if (!string.IsNullOrWhiteSpace(value))
                _objectNames[property.Name] = value.Length > 80 ? value[..80] : value;
        }
    }

    private void SaveObjectNames()
    {
        var directory = Path.GetDirectoryName(_namesFilePath)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = _namesFilePath + ".tmp";
        var json = JsonSerializer.Serialize(_objectNames, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(temporaryPath, json);
        File.Move(temporaryPath, _namesFilePath, true);
    }

    private void LoadSelectionShadowColor(string palettePath)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(palettePath));
        var root = document.RootElement;
        _canvasBackground = SKColor.Parse(root.GetProperty("background").GetProperty("canvas").GetString()!);
        _selectionShadow = SKColor.Parse(root.GetProperty("shadow").GetProperty("color").GetString()!);
    }

    private static string FindProjectRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "energy_map_viewer.svg")))
                return current.FullName;

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Не найдена папка проекта с файлом energy_map_viewer.svg.");
    }

    private void SceneCanvas_PaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(_canvasBackground);

        var scaleX = e.Info.Width / SceneWidth;
        var scaleY = e.Info.Height / SceneHeight;

        canvas.Save();
        canvas.Scale(scaleX, scaleY);
        foreach (var sceneObject in _sceneObjects)
        {
            if (!ReferenceEquals(sceneObject, _selectedObject))
                canvas.DrawPicture(sceneObject.Picture);
        }

        if (_selectedObject is not null)
            DrawRaisedObject(canvas, _selectedObject);
        canvas.Restore();
    }

    private void DrawRaisedObject(SKCanvas canvas, SceneObjectState sceneObject)
    {
        using var shadowFilter = SKColorFilter.CreateBlendMode(_selectionShadow, SKBlendMode.SrcIn);
        using var shadowPaint = new SKPaint
        {
            IsAntialias = true,
            Color = new SKColor(255, 255, 255, 190),
            ColorFilter = shadowFilter
        };

        // Силуэт остаётся в исходном положении, а сам объект приподнимается на 8 пикселей.
        canvas.DrawPicture(sceneObject.Picture, shadowPaint);

        canvas.Save();
        canvas.Translate(-8, -8);
        canvas.DrawPicture(sceneObject.Picture);
        canvas.Restore();
    }

    private void SceneCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_sceneObjects.Count == 0 || SceneCanvas.ActualWidth <= 0 || SceneCanvas.ActualHeight <= 0)
            return;

        var position = e.GetPosition(SceneCanvas);
        var sceneX = (float)(position.X / SceneCanvas.ActualWidth * SceneWidth);
        var sceneY = (float)(position.Y / SceneCanvas.ActualHeight * SceneHeight);

        var hit = _sceneObjects
            .Where(item => item.Selectable && item.HitBounds.Any(bounds => bounds.Contains(sceneX, sceneY)))
            .OrderByDescending(item => item.RelativePath.Contains("Energy_Flow_", StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .ThenByDescending(item => _sceneObjects.IndexOf(item))
            .FirstOrDefault();

        if (hit is null)
            return;

        SelectObject(hit);
        e.Handled = true;
    }

    private void SelectObject(SceneObjectState? sceneObject)
    {
        _selectedObject = sceneObject;
        if (sceneObject is null)
        {
            ObjectDetailsPanel.Visibility = Visibility.Collapsed;
            SelectedObjectName.Text = string.Empty;
            ObjectNameInput.Text = string.Empty;
        }
        else
        {
            ObjectDetailsPanel.Visibility = Visibility.Visible;
            SelectedObjectName.Text = sceneObject.DisplayName;
            ObjectNameInput.Text = sceneObject.DisplayName;
            StatusText.Text = $"Выбран объект: {sceneObject.DisplayName}";
            if (sceneObject.TreeItem is not null && !sceneObject.TreeItem.IsSelected)
                sceneObject.TreeItem.IsSelected = true;
        }

        SceneCanvas.InvalidateVisual();
    }

    private void ObjectTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is TreeViewItem { Tag: SceneObjectState sceneObject })
            SelectObject(sceneObject);
    }

    private void RenameObject_Click(object sender, RoutedEventArgs e) => RenameSelectedObject();

    private void ObjectNameInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            RenameSelectedObject();
            e.Handled = true;
        }
    }

    private void RenameSelectedObject()
    {
        if (_selectedObject is null)
            return;

        var newName = ObjectNameInput.Text.Trim();
        if (string.IsNullOrWhiteSpace(newName))
        {
            MessageBox.Show("Название не может быть пустым.", "Переименование объекта",
                MessageBoxButton.OK, MessageBoxImage.Information);
            ObjectNameInput.Text = _selectedObject.DisplayName;
            return;
        }

        if (newName.Length > 80)
            newName = newName[..80];

        var previousName = _selectedObject.DisplayName;
        var hadPreviousSavedName = _objectNames.TryGetValue(_selectedObject.Id, out var previousSavedName);

        _selectedObject.DisplayName = newName;
        _objectNames[_selectedObject.Id] = newName;
        if (_selectedObject.TreeItem is not null)
            _selectedObject.TreeItem.Header = newName;
        SelectedObjectName.Text = newName;
        ObjectNameInput.Text = newName;

        try
        {
            SaveObjectNames();
            StatusText.Text = $"Объект переименован: {newName}";
        }
        catch (Exception exception)
        {
            _selectedObject.DisplayName = previousName;
            if (hadPreviousSavedName)
                _objectNames[_selectedObject.Id] = previousSavedName!;
            else
                _objectNames.Remove(_selectedObject.Id);
            if (_selectedObject.TreeItem is not null)
                _selectedObject.TreeItem.Header = previousName;
            SelectedObjectName.Text = previousName;
            ObjectNameInput.Text = previousName;

            MessageBox.Show("Не удалось сохранить название объекта рядом с программой:" +
                            Environment.NewLine + exception.Message,
                "Solar Power Plant", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void DisposeScene()
    {
        foreach (var sceneObject in _sceneObjects)
            sceneObject.Svg.Dispose();
        _sceneObjects.Clear();
        _selectedObject = null;
    }

    private void RefreshScene_Click(object sender, RoutedEventArgs e) => ReloadScene();

    private void ReloadScene()
    {
        if (string.IsNullOrWhiteSpace(_projectRoot))
            return;

        try
        {
            var layers = SceneComposer.BuildLayers(_projectRoot, AppContext.BaseDirectory);
            LoadSceneLayers(layers);
            BuildObjectTree();
            SceneCanvas.InvalidateVisual();
            StatusText.Text = $"Сцена обновлена  |  Объектов: {_sceneObjects.Count}";
        }
        catch (Exception exception)
        {
            MessageBox.Show("Не удалось обновить сцену:" + Environment.NewLine + exception.Message,
                "Solar Power Plant", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void DeleteSelectedObject_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedObject is null || _objectTrash is null)
            return;

        var selected = _selectedObject;
        try
        {
            _objectTrash.MoveToTrash(selected.Id, selected.DisplayName, selected.RelativePath, false);
            ReloadScene();
            StatusText.Text = $"Объект перемещён в корзину: {selected.DisplayName}";
        }
        catch (Exception exception)
        {
            MessageBox.Show("Не удалось переместить объект в корзину:" +
                            Environment.NewLine + exception.Message,
                "Solar Power Plant", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenTrash_Click(object sender, RoutedEventArgs e)
    {
        if (_objectTrash is null)
            return;

        var window = new ObjectTrashWindow(_objectTrash) { Owner = this };
        window.ShowDialog();
        ReloadScene();
    }

    private void FitScene_Click(object sender, RoutedEventArgs e) => SceneCanvas.InvalidateVisual();

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private void ProjectInfo_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(_projectRoot, "Папка проекта", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void Update_Click(object sender, RoutedEventArgs e)
    {
        var window = new UpdateWindow { Owner = this };
        window.ShowDialog();
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(
            "Solar Power Plant\nПросмотр энергетической схемы дома.\nГрафика собрана из независимых SVG-объектов.",
            "О программе",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private sealed class SceneObjectState(
        string id,
        string relativePath,
        string displayName,
        bool selectable,
        IReadOnlyList<SKRect> hitBounds,
        SKSvg svg,
        SKPicture picture)
    {
        public string Id { get; } = id;
        public string RelativePath { get; } = relativePath;
        public string DisplayName { get; set; } = displayName;
        public bool Selectable { get; } = selectable;
        public IReadOnlyList<SKRect> HitBounds { get; } = hitBounds;
        public SKSvg Svg { get; } = svg;
        public SKPicture Picture { get; } = picture;
        public TreeViewItem? TreeItem { get; set; }
    }
}
