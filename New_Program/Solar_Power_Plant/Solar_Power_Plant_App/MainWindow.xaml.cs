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
    private string _projectRoot = string.Empty;
    private string _namesFilePath = string.Empty;
    private SKColor _canvasBackground;
    private SKColor _selectionGlow;
    private SKColor _selectionOutline;
    private SKColor _selectionFill;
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
            _namesFilePath = Path.Combine(appBase, "Data", "object-names.json");
            LoadObjectNames();

            var layers = SceneComposer.BuildLayers(_projectRoot, appBase);
            LoadSelectionColors(Path.Combine(appBase, "themes", "workspace", "colors.json"));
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
        foreach (var layer in layers)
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

    private void LoadSelectionColors(string palettePath)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(palettePath));
        var selection = document.RootElement.GetProperty("selection");
        _canvasBackground = SKColor.Parse(document.RootElement.GetProperty("background").GetProperty("canvas").GetString()!);
        _selectionGlow = SKColor.Parse(selection.GetProperty("glow").GetString()!);
        _selectionOutline = SKColor.Parse(selection.GetProperty("outline").GetString()!);
        _selectionFill = SKColor.Parse(selection.GetProperty("fill").GetString()!);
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
            canvas.DrawPicture(sceneObject.Picture);

        if (_selectedObject is not null)
            DrawSelection(canvas, _selectedObject.HitBounds);
        canvas.Restore();
    }

    private void DrawSelection(SKCanvas canvas, IReadOnlyList<SKRect> objectBounds)
    {
        foreach (var objectBound in objectBounds)
        {
            var bounds = new SKRect(
                objectBound.Left - 8,
                objectBound.Top - 8,
                objectBound.Right + 8,
                objectBound.Bottom + 8);

            using (var glowWide = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 18,
                Color = WithAlpha(_selectionGlow, 38)
            })
                canvas.DrawRoundRect(bounds, 12, 12, glowWide);

            using (var glowTight = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 8,
                Color = WithAlpha(_selectionGlow, 105)
            })
                canvas.DrawRoundRect(bounds, 12, 12, glowTight);

            using (var surface = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Fill,
                Color = WithAlpha(_selectionFill, 34)
            })
                canvas.DrawRoundRect(bounds, 12, 12, surface);

            using (var outline = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 3,
                Color = _selectionOutline
            })
                canvas.DrawRoundRect(bounds, 12, 12, outline);

            var topEdge = new SKRect(bounds.Left + 8, bounds.Top + 3, bounds.Right - 8, bounds.Top + 6);
            using var highlight = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Fill,
                Color = WithAlpha(_selectionOutline, 190)
            };
            canvas.DrawRoundRect(topEdge, 2, 2, highlight);
        }
    }

    private static SKColor WithAlpha(SKColor color, byte alpha) =>
        new(color.Red, color.Green, color.Blue, alpha);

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

    private void RefreshScene_Click(object sender, RoutedEventArgs e) => MainWindow_Loaded(this, e);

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
