using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ExplorerTemplate.HomeEnergy.Models;

namespace ExplorerTemplate.HomeEnergy.Charts;

public static class HomeEnergyChartRenderer
{
    private static readonly TimeSpan MaximumContinuousGap = TimeSpan.FromMinutes(15);

    public static void Render(Canvas canvas, IReadOnlyList<TelemetrySample> samples,
        int chartType, bool showVoltage, bool showPower, bool showEnergy,
        Brush voltageBrush, Brush powerBrush, Brush energyBrush)
    {
        canvas.Children.Clear();
        var groups = new List<(string Metric, Brush Brush)>();
        if (showVoltage) groups.Add(("voltage", voltageBrush));
        if (showPower) groups.Add(("power", powerBrush));
        if (showEnergy) groups.Add(("energy_counter", energyBrush));
        var width = canvas.ActualWidth;
        var height = canvas.ActualHeight;
        if (width < 30 || height < 30) return;

        foreach (var series in groups)
        {
            var values = samples.Where(x => x.Origin == MeasurementOrigin.Real &&
                (x.Quality is MeasurementQuality.Valid or MeasurementQuality.Estimated) &&
                x.MetricId.Equals(series.Metric, StringComparison.OrdinalIgnoreCase))
                .OrderBy(x => x.TimestampUtc).ToArray();
            if (values.Length == 0) continue;
            var min = values.Min(x => x.Value);
            var max = values.Max(x => x.Value);
            var span = Math.Max(0.0001, max - min);
            var firstTime = values[0].TimestampUtc;
            var totalMilliseconds = Math.Max(1d, (values[^1].TimestampUtc - firstTime).TotalMilliseconds);
            var points = values.Select(x => new Point(
                8 + (x.TimestampUtc - firstTime).TotalMilliseconds / totalMilliseconds * (width - 16),
                height - 12 - (x.Value - min) / span * (height - 24))).ToArray();

            var segments = new List<List<Point>>();
            var segment = new List<Point>();
            for (var i = 0; i < points.Length; i++)
            {
                if (i > 0 && values[i].TimestampUtc - values[i - 1].TimestampUtc > MaximumContinuousGap)
                {
                    if (segment.Count > 0) segments.Add(segment);
                    segment = [];
                }
                segment.Add(points[i]);
            }
            if (segment.Count > 0) segments.Add(segment);

            switch (chartType)
            {
                case 1:
                    var barWidth = Math.Max(2, Math.Min(12, (width - 16) / values.Length * 0.7));
                    for (var i = 0; i < points.Length; i++)
                    {
                        var bar = new Rectangle
                        {
                            Width = barWidth,
                            Height = Math.Max(1, height - 12 - points[i].Y),
                            Fill = series.Brush,
                            Opacity = 0.7
                        };
                        Canvas.SetLeft(bar, points[i].X - barWidth / 2);
                        Canvas.SetTop(bar, points[i].Y);
                        canvas.Children.Add(bar);
                    }
                    break;
                case 2:
                    foreach (var part in segments.Where(x => x.Count >= 2))
                    {
                        var area = new Polygon { Fill = series.Brush, Opacity = 0.22 };
                        foreach (var point in part) area.Points.Add(point);
                        area.Points.Add(new Point(part[^1].X, height - 12));
                        area.Points.Add(new Point(part[0].X, height - 12));
                        canvas.Children.Add(area);
                        canvas.Children.Add(new Polyline { Stroke = series.Brush, StrokeThickness = 1.8, Points = new PointCollection(part) });
                    }
                    break;
                case 3:
                    foreach (var part in segments.Where(x => x.Count >= 2))
                    {
                        var stepPoints = new List<Point>();
                        for (var i = 0; i < part.Count; i++)
                        {
                            if (i > 0) stepPoints.Add(new Point(part[i].X, part[i - 1].Y));
                            stepPoints.Add(part[i]);
                        }
                        canvas.Children.Add(new Polyline { Stroke = series.Brush, StrokeThickness = 2, Points = new PointCollection(stepPoints) });
                    }
                    break;
                case 4:
                    foreach (var point in points)
                    {
                        var marker = new Ellipse { Width = 6, Height = 6, Fill = series.Brush };
                        Canvas.SetLeft(marker, point.X - 3);
                        Canvas.SetTop(marker, point.Y - 3);
                        canvas.Children.Add(marker);
                    }
                    break;
                default:
                    foreach (var part in segments.Where(x => x.Count >= 2))
                        canvas.Children.Add(new Polyline { Stroke = series.Brush, StrokeThickness = 2, Points = new PointCollection(part) });
                    break;
            }
        }
    }
}
