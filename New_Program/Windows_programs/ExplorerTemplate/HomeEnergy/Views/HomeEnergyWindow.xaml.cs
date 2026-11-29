using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using ExplorerTemplate.HomeEnergy.Admin;
using ExplorerTemplate.HomeEnergy.Models;
using ExplorerTemplate.HomeEnergy.Networking;
using ExplorerTemplate.HomeEnergy.Services;
using ExplorerTemplate.HomeEnergy.Storage;

namespace ExplorerTemplate.HomeEnergy.Views;

public partial class HomeEnergyWindow : Window
{
    private readonly HomeEnergyDataStore _store = new();
    private IReadOnlyList<TelemetrySample> _samples = [];
    private HomeEnergySettings _settings = new();
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly HomeEnergyService _poller;
    private bool _refreshing;
    private DateTime _fromUtc;
    private DateTime _toUtc;

    public HomeEnergyWindow()
    {
        InitializeComponent();
        _poller = new HomeEnergyService(new HttpJsonTelemetryTransport(), _store);
        _refreshTimer.Tick += async (_, _) => await RefreshAsync();
        Closed += (_, _) => _refreshTimer.Stop();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        var now = DateTime.Now;
        FromDatePicker.SelectedDate = now.Date.AddDays(-7);
        ToDatePicker.SelectedDate = now.Date;
        await RefreshAsync();
        _refreshTimer.Start();
    }

    private async void ApplyPeriod_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private async void Aggregation_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) BuildEnergyBuckets(); }
    private void ChartOptions_Changed(object sender, RoutedEventArgs e) => RenderChart();
    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => RenderChart();

    private async Task RefreshAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            var settings = await _store.LoadSettingsAsync();
            _settings = settings;
            if (settings.Devices.Any(x => x.IsEnabled && !string.IsNullOrWhiteSpace(x.Host)))
            {
                await _poller.PollOnceAsync();
                var states = _poller.ConnectionStates.ToArray();
                ConnectionText.Text = states.Length == 0 ? "Нет активных устройств" :
                    $"На связи: {states.Count(x => x.IsOnline)} из {states.Length}";
            }
            else ConnectionText.Text = "Источники не настроены";

            var now = DateTime.Now;
            if (PeriodBox.SelectedIndex != 4)
            {
                var days = PeriodBox.SelectedIndex switch { 0 => 0, 1 => 7, 2 => 30, _ => 365 };
                FromDatePicker.SelectedDate = days == 0 ? now.Date : now.AddDays(-days);
                ToDatePicker.SelectedDate = now.Date;
            }
            var localFrom = FromDatePicker.SelectedDate?.Date ?? now.Date.AddDays(-7);
            var localTo = (ToDatePicker.SelectedDate?.Date ?? now.Date).AddDays(1).AddTicks(-1);
            if (localFrom > localTo) (localFrom, localTo) = (localTo, localFrom);
            _fromUtc = DateTime.SpecifyKind(localFrom, DateTimeKind.Local).ToUniversalTime();
            _toUtc = DateTime.SpecifyKind(localTo, DateTimeKind.Local).ToUniversalTime();
            RangeText.Text = $"{localFrom:g} — {localTo:g}";
            _samples = await _store.ReadSamplesAsync(_fromUtc, _toUtc);
            var real = _samples.Where(IsUsableReal).ToArray();
            var voltage = real.Where(x => IsMetric(x, "voltage")).OrderBy(x => x.TimestampUtc).ToArray();
            var latest = voltage.LastOrDefault();
            VoltageValue.Text = latest is null ? "— В" : $"{latest.Value:F1} {latest.Unit}";
            var extremes = EnergyCalculator.GetVoltageExtremes(real);
            VoltageExtremesText.Text = extremes.Minimum is null ? "— / — В" : $"{extremes.Minimum:F1} / {extremes.Maximum:F1} {extremes.Unit}";
            ExtremesTimeText.Text = extremes.MinimumAtUtc is null ? "Нет данных" :
                $"Мин: {extremes.MinimumAtUtc.Value.ToLocalTime():g}; макс: {extremes.MaximumAtUtc!.Value.ToLocalTime():g}";
            var hasEnergy = _settings.Devices.Any(d =>
            {
                var metric = d.EnergyMode switch
                {
                    EnergyCalculationMode.CumulativeCounter => "energy_counter",
                    EnergyCalculationMode.IntervalEnergy => "energy_interval",
                    _ => "power"
                };
                return real.Any(x => x.DeviceId == d.DeviceId && IsMetric(x, metric));
            });
            EnergyValue.Text = hasEnergy ? (CalculateEnergy(real, _settings) / 1000d).ToString("F2") + " кВт·ч" : "— кВт·ч";
            DataModeText.Text = real.Length == 0 ? "Нет реальных измерений" : $"Реальных измерений: {real.Length}";
            BuildEnergyBuckets();
            RenderChart();
        }
        finally { _refreshing = false; }
    }

    private static bool IsUsableReal(TelemetrySample x) =>
        x.Origin == MeasurementOrigin.Real &&
        x.Quality is MeasurementQuality.Valid or MeasurementQuality.Estimated;

    private static bool IsMetric(TelemetrySample x, string metric) =>
        x.MetricId.Equals(metric, StringComparison.OrdinalIgnoreCase);

    private static double ToWh(TelemetrySample x) =>
        x.Unit.Equals("kWh", StringComparison.OrdinalIgnoreCase) ? x.Value * 1000d : x.Value;

    private static double ToWatts(TelemetrySample x) =>
        x.Unit.Equals("kW", StringComparison.OrdinalIgnoreCase) ? x.Value * 1000d : x.Value;

    private static IEnumerable<(DateTime AtLocal, double Wh)> EnergyIntervals(
        IEnumerable<TelemetrySample> samples, HomeEnergySettings settings)
    {
        var items = samples.ToArray();
        foreach (var device in settings.Devices)
        {
            var deviceSamples = items.Where(x => x.DeviceId == device.DeviceId).ToArray();
            var metric = device.EnergyMode switch
            {
                EnergyCalculationMode.CumulativeCounter => "energy_counter",
                EnergyCalculationMode.IntervalEnergy => "energy_interval",
                _ => "power"
            };
            foreach (var group in deviceSamples.Where(x => IsMetric(x, metric)).GroupBy(x => x.SensorId))
            {
                var ordered = group.OrderBy(x => x.TimestampUtc).ToArray();
                if (device.EnergyMode == EnergyCalculationMode.CumulativeCounter)
                {
                    for (var i = 1; i < ordered.Length; i++)
                    {
                        var delta = EnergyCalculator.FromCumulativeCounter(ToWh(ordered[i - 1]), ToWh(ordered[i]));
                        if (delta.HasValue) yield return (ordered[i].TimestampUtc.ToLocalTime(), delta.Value);
                    }
                }
                else if (device.EnergyMode == EnergyCalculationMode.IntegratePower)
                {
                    for (var i = 1; i < ordered.Length; i++)
                    {
                        var delta = EnergyCalculator.IntegratePowerWh(ToWatts(ordered[i - 1]), ordered[i - 1].TimestampUtc,
                            ToWatts(ordered[i]), ordered[i].TimestampUtc, TimeSpan.FromMinutes(15));
                        if (delta.HasValue) yield return (ordered[i].TimestampUtc.ToLocalTime(), delta.Value);
                    }
                }
                else
                {
                    foreach (var sample in ordered)
                        yield return (sample.TimestampUtc.ToLocalTime(), ToWh(sample));
                }
            }
        }
    }

    private static double CalculateEnergy(IEnumerable<TelemetrySample> samples, HomeEnergySettings settings) =>
        EnergyIntervals(samples, settings).Sum(x => x.Wh);

    private void BuildEnergyBuckets()
    {
        if (!IsLoaded) return;
        var buckets = new SortedDictionary<DateTime, double>();
        foreach (var item in EnergyIntervals(_samples.Where(IsUsableReal), _settings))
        {
            var key = AggregationBox.SelectedIndex switch
            {
                1 => item.AtLocal.Date.AddDays(-(((int)item.AtLocal.DayOfWeek + 6) % 7)),
                2 => new DateTime(item.AtLocal.Year, item.AtLocal.Month, 1),
                _ => item.AtLocal.Date
            };
            buckets[key] = buckets.GetValueOrDefault(key) + item.Wh / 1000d;
        }
        EnergyBucketsGrid.ItemsSource = buckets.Select(x => new EnergyBucketRow(
            AggregationBox.SelectedIndex switch { 1 => $"Неделя с {x.Key:dd.MM.yyyy}", 2 => x.Key.ToString("MMMM yyyy"), _ => x.Key.ToString("dd.MM.yyyy") },
            x.Value)).ToArray();
    }

    private void RenderChart()
    {
        if (ChartCanvas is null) return;
        ChartCanvas.Children.Clear();
        var groups = new List<(string Metric, string Unit, Brush Brush, bool Enabled)>();
        if (ShowVoltageBox.IsChecked == true) groups.Add(("voltage", "V", (Brush)FindResource("Workspace.chart.series.voltage"), true));
        if (ShowPowerBox.IsChecked == true) groups.Add(("power", "W", (Brush)FindResource("Workspace.chart.series.power"), true));
        if (ShowEnergyBox.IsChecked == true) groups.Add(("energy_counter", "Wh", (Brush)FindResource("Workspace.chart.series.energy"), true));
        var width = ChartCanvas.ActualWidth; var height = ChartCanvas.ActualHeight;
        if (width < 30 || height < 30) return;

        foreach (var series in groups)
        {
            var values = _samples.Where(IsUsableReal).Where(x => IsMetric(x, series.Metric))
                .OrderBy(x => x.TimestampUtc).ToArray();
            if (values.Length == 0) continue;
            var min = values.Min(x => x.Value); var max = values.Max(x => x.Value);
            var span = Math.Max(0.0001, max - min);
            var points = values.Select((x, i) => new Point(
                8 + (values.Length == 1 ? 0 : i * (width - 16) / (values.Length - 1)),
                height - 12 - (x.Value - min) / span * (height - 24))).ToArray();
            switch (ChartTypeBox.SelectedIndex)
            {
                case 1:
                    var barWidth = Math.Max(2, Math.Min(12, (width - 16) / values.Length * 0.7));
                    for (var i = 0; i < points.Length; i++)
                        ChartCanvas.Children.Add(new Rectangle { Width = barWidth, Height = Math.Max(1, height - 12 - points[i].Y),
                            Fill = series.Brush, Opacity = 0.7, Canvas.Left = points[i].X - barWidth / 2, Canvas.Top = points[i].Y });
                    break;
                case 2:
                    var area = new Polygon { Fill = series.Brush, Opacity = 0.22 };
                    foreach (var point in points) area.Points.Add(point);
                    area.Points.Add(new Point(points[^1].X, height - 12));
                    area.Points.Add(new Point(points[0].X, height - 12));
                    ChartCanvas.Children.Add(area);
                    ChartCanvas.Children.Add(new Polyline { Stroke = series.Brush, StrokeThickness = 1.8, Points = new PointCollection(points) });
                    break;
                case 3:
                    var stepPoints = new List<Point>();
                    for (var i = 0; i < points.Length; i++)
                    {
                        if (i > 0) stepPoints.Add(new Point(points[i].X, points[i - 1].Y));
                        stepPoints.Add(points[i]);
                    }
                    ChartCanvas.Children.Add(new Polyline { Stroke = series.Brush, StrokeThickness = 2, Points = new PointCollection(stepPoints) });
                    break;
                case 4:
                    foreach (var point in points)
                        ChartCanvas.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = series.Brush,
                            Canvas.Left = point.X - 3, Canvas.Top = point.Y - 3 });
                    break;
                default:
                    ChartCanvas.Children.Add(new Polyline { Stroke = series.Brush, StrokeThickness = 2, Points = new PointCollection(points) });
                    break;
            }
        }
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var window = new HomeEnergyAdminWindow { Owner = this };
        window.ShowDialog();
        _ = RefreshAsync();
    }
}

public sealed record EnergyBucketRow(string Period, double ConsumptionKWh);
