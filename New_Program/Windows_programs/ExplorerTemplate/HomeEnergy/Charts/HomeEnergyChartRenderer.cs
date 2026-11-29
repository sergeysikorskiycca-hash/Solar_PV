using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ExplorerTemplate.HomeEnergy.Models;

namespace ExplorerTemplate.HomeEnergy.Charts;

public static class HomeEnergyChartRenderer
{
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
            var points = values.Select((x, i) => new Point(
                8 + (values.Length == 1 ? 0 : i * (width - 16) / (values.Length - 1)),
                height - 12 - (x.Value - min) / span * (height - 24))).ToArray();

            switch (chartType)
            {
                case 1:
                    var barWidth = Math.Max(2, Math.Min(12, (width - 16) / values.Length * 0.7));
                    for (var i = 0; i < points.Length; i++)
                        canvas.Children.Add(new Rectangle
                        {
                            Width = barWidth,
                            Height = Math.Max(1, height - 12 - points[i].Y),
                            Fill = series.Brush,
                            Opacity = 0.7,
                            Canvas.Left = points[i].X - barWidth / 2,
                            Canvas.Top = points[i].Y
                        });
                    break;
                case 2:
                    var area = new Polygon { Fill = series.Brush, Opacity = 0.22 };
                    foreach (var point in points) area.Points.Add(point);
                    area.Points.Add(new Point(points[^1].X, height - 12));
                    area.Points.Add(new Point(points[0].X, height - 12));
                    canvas.Children.Add(area);
                    canvas.Children.Add(new Polyline { Stroke = series.Brush, StrokeThickness = 1.8, Points = new PointCollection(points) });
                    break;
                case 3:
                    var stepPoints = new List<Point>();
                    for (var i = 0; i < points.Length; i++)
                    {
                        if (i > 0) stepPoints.Add(new Point(points[i].X, points[i - 1].Y));
                        stepPoints.Add(points[i]);
                    }
                    canvas.Children.Add(new Polyline { Stroke = series.Brush, StrokeThickness = 2, Points = new PointCollection(stepPoints) });
                    break;
                case 4:
                    foreach (var point in points)
                        canvas.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = series.Brush,
                            Canvas.Left = point.X - 3, Canvas.Top = point.Y - 3 });
                    break;
                default:
                    canvas.Children.Add(new Polyline { Stroke = series.Brush, StrokeThickness = 2, Points = new PointCollection(points) });
                    break;
            }
        }
    }
}
