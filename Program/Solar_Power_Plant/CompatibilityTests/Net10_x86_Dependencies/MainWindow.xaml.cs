using System.IO.Ports;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;
using Svg.Skia;

namespace SolarPowerPlant.DependenciesTest;

public partial class MainWindow : Window
{
    private SKSvg? _svg;
    private SKPicture? _picture;

    public MainWindow()
    {
        InitializeComponent();
        SystemInfo.Text =
            $" .NET: {RuntimeInformation.FrameworkDescription}\n" +
            $"Процесс: {(Environment.Is64BitProcess ? "64-bit" : "32-bit")} / {RuntimeInformation.ProcessArchitecture}\n" +
            $"ОС: {(Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit")} / {Environment.OSVersion.Version}";
        Loaded += (_, _) => RunChecks();
        Closed += (_, _) =>
        {
            _svg?.Dispose();
            _picture?.Dispose();
        };
    }

    private void RunChecks_Click(object sender, RoutedEventArgs e) => RunChecks();

    private void RunChecks()
    {
        var output = new StringBuilder();
        output.AppendLine("РЕЗУЛЬТАТ ПРОВЕРКИ ЗАВИСИМОСТЕЙ");
        output.AppendLine();

        Check(output, "SkiaSharp core", () =>
        {
            using var bitmap = new SKBitmap(32, 32);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.DarkSlateBlue);
            using var paint = new SKPaint { Color = SKColors.LimeGreen, StrokeWidth = 3 };
            canvas.DrawLine(2, 2, 30, 30, paint);
            return $"native Skia загружена; bitmap {bitmap.Width}x{bitmap.Height}";
        });

        Check(output, "Svg.Skia", () =>
        {
            const string svgText = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"120\" height=\"60\"><rect x=\"2\" y=\"2\" width=\"116\" height=\"56\" rx=\"8\" fill=\"#2878b8\"/><circle cx=\"32\" cy=\"30\" r=\"14\" fill=\"#f5d547\"/></svg>";
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(svgText));
            var svg = new SKSvg();
            var picture = svg.Load(stream);
            if (picture is null)
            {
                svg.Dispose();
                throw new InvalidOperationException("Svg.Skia вернула пустой рисунок.");
            }
            if (picture.CullRect.Width <= 0 || picture.CullRect.Height <= 0)
                throw new InvalidOperationException("SVG имеет нулевой размер.");
            _svg?.Dispose();
            _picture?.Dispose();
            _svg = svg;
            _picture = picture;
            SkiaCanvas.InvalidateVisual();
            return $"SVG загружен; размер {picture.CullRect.Width:0}x{picture.CullRect.Height:0}";
        });

        Check(output, "System.IO.Ports", () =>
        {
            var ports = SerialPort.GetPortNames().OrderBy(x => x).ToArray();
            return ports.Length == 0 ? "библиотека работает; COM-порты не найдены" : "COM: " + string.Join(", ", ports);
        });

        Check(output, "System.Management / WMI", () =>
        {
            using var searcher = new ManagementObjectSearcher("SELECT Caption FROM Win32_OperatingSystem");
            using var collection = searcher.Get();
            var item = collection.Cast<ManagementObject>().FirstOrDefault()
                ?? throw new InvalidOperationException("WMI не вернул сведения об ОС.");
            using (item)
                return item["Caption"]?.ToString() ?? "WMI работает; название ОС не получено";
        });

        Results.Text = output.ToString();
    }

    private static void Check(StringBuilder output, string name, Func<string> action)
    {
        try
        {
            output.AppendLine($"[OK] {name}: {action()}");
        }
        catch (Exception ex)
        {
            output.AppendLine($"[ОШИБКА] {name}: {ex.GetType().Name}: {ex.Message}");
        }
        output.AppendLine();
    }

    private void SkiaCanvas_PaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.WhiteSmoke);
        if (_picture is null)
        {
            using var paint = new SKPaint { Color = SKColors.DimGray, TextSize = 18 };
            canvas.DrawText("SVG ещё не загружен", 12, 32, paint);
            return;
        }

        var bounds = _picture.CullRect;
        var scale = Math.Min(e.Info.Width / bounds.Width, e.Info.Height / bounds.Height);
        canvas.Save();
        canvas.Translate((e.Info.Width - bounds.Width * scale) / 2f, (e.Info.Height - bounds.Height * scale) / 2f);
        canvas.Scale(scale);
        canvas.DrawPicture(_picture);
        canvas.Restore();
    }
}
