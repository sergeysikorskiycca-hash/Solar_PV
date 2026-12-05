using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;
using Svg.Skia;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace SolarPowerPlant;

public partial class MainWindow : Window
{
    private SKSvg? _svg;
    private SKPicture? _picture;
    private SKColor _canvasBackground;
    private string _projectRoot = string.Empty;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
        Closed += (_, _) => _svg?.Dispose();
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _projectRoot = FindProjectRoot();
            var appBase = AppContext.BaseDirectory;
            var sceneText = SceneComposer.Build(_projectRoot, appBase);

            var palettePath = Path.Combine(appBase, "themes", "workspace", "colors.json");
            _canvasBackground = ReadCanvasBackground(palettePath);

            var newSvg = new SKSvg();
            using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(sceneText));
            _picture = newSvg.Load(stream);

            if (_picture is null)
            {
                newSvg.Dispose();
                throw new InvalidDataException("Svg.Skia не смог подготовить собранную энергетическую сцену.");
            }

            _svg?.Dispose();
            _svg = newSvg;
            SceneCanvas.InvalidateVisual();
            StatusText.Text = "Готово  |  Объектов сцены: 13  |  SVG-компоненты загружены отдельно";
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

    private static SKColor ReadCanvasBackground(string palettePath)
    {
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(palettePath));
        var value = document.RootElement
            .GetProperty("background")
            .GetProperty("canvas")
            .GetString();

        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidDataException("В рабочей палитре отсутствует background.canvas.");

        return SKColor.Parse(value);
    }

    private void SceneCanvas_PaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(_canvasBackground);

        if (_picture is null || _picture.CullRect.Width <= 0 || _picture.CullRect.Height <= 0)
            return;

        var source = _picture.CullRect;
        var scaleX = e.Info.Width / source.Width;
        var scaleY = e.Info.Height / source.Height;

        canvas.Save();
        canvas.Scale(scaleX, scaleY);
        canvas.DrawPicture(_picture);
        canvas.Restore();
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

    private void ProjectTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is TreeViewItem item)
            StatusText.Text = $"Выбрано: {item.Header}";
    }
}