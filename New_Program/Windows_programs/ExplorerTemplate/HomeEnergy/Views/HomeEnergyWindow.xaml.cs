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
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private bool _refreshing;

    public HomeEnergyWindow()
    {
        InitializeComponent();
        _refreshTimer.Tick += async (_, _) => await RefreshAsync();
        Closed += (_, _) => _refreshTimer.Stop();
    }
    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        await RefreshAsync();
        _refreshTimer.Start();
    }
    private async void Period_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) await RefreshAsync(); }
    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => RenderVoltageChart();

    private async Task RefreshAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
        var settings = await _store.LoadSettingsAsync();
        if (settings.Devices.Any(x => x.IsEnabled && !string.IsNullOrWhiteSpace(x.Host)))
        {
            var poller = new HomeEnergyService(new HttpJsonTelemetryTransport(), _store);
            await poller.PollOnceAsync();
            var states = poller.ConnectionStates.ToArray();
            ConnectionText.Text = states.Length == 0 ? "Нет активных устройств" :
                $"На связи: {states.Count(x => x.IsOnline)} из {states.Length}";
        }
        else ConnectionText.Text = "Источники не настроены";

        var now = DateTime.UtcNow;
        var from = PeriodBox.SelectedIndex switch
        {
            0 => now.Date, 1 => now.AddDays(-7), 2 => now.AddDays(-30), _ => now.AddMonths(-12)
        };
        RangeText.Text = $"{from.ToLocalTime():g} — {now.ToLocalTime():g}";
        _samples = await _store.ReadSamplesAsync(from, now);
        var real = _samples.Where(x => x.Origin == MeasurementOrigin.Real && x.Quality == MeasurementQuality.Valid).ToArray();
        var voltage = real.Where(x => x.MetricId.Equals("voltage", StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.TimestampUtc).ToArray();
        var latest = voltage.LastOrDefault();
        VoltageValue.Text = latest is null ? "— В" : $"{latest.Value:F1} {latest.Unit}";
        var extremes = EnergyCalculator.GetVoltageExtremes(real);
        VoltageExtremesText.Text = extremes.Minimum is null ? "— / — В" : $"{extremes.Minimum:F1} / {extremes.Maximum:F1} {extremes.Unit}";
        ExtremesTimeText.Text = extremes.MinimumAtUtc is null ? "Нет данных" :
            $"Мин: {extremes.MinimumAtUtc.Value.ToLocalTime():g}; макс: {extremes.MaximumAtUtc!.Value.ToLocalTime():g}";
        EnergyValue.Text = (CalculateEnergy(real) / 1000d).ToString("F2") + " кВт·ч";
        DataModeText.Text = real.Length == 0 ? "Нет реальных измерений" : $"Реальных измерений: {real.Length}";
        ChartCountText.Text = $"Точек напряжения: {voltage.Length}";
        RenderVoltageChart();
        }
        finally { _refreshing = false; }
    }

    private static double CalculateEnergy(IEnumerable<TelemetrySample> samples)
    {
        double totalWh = 0;
        var materialized = samples.ToArray();
        foreach (var group in materialized.Where(x => x.MetricId.Equals("energy_counter", StringComparison.OrdinalIgnoreCase)).GroupBy(x => x.SensorId))
        {
            var ordered = group.OrderBy(x => x.TimestampUtc).ToArray();
            for (var i = 1; i < ordered.Length; i++)
            {
                var a = ordered[i - 1].Unit.Equals("kWh", StringComparison.OrdinalIgnoreCase) ? ordered[i - 1].Value * 1000d : ordered[i - 1].Value;
                var b = ordered[i].Unit.Equals("kWh", StringComparison.OrdinalIgnoreCase) ? ordered[i].Value * 1000d : ordered[i].Value;
                var delta = EnergyCalculator.FromCumulativeCounter(a, b);
                if (delta.HasValue) totalWh += delta.Value;
            }
        }
        foreach (var group in materialized.Where(x => x.MetricId.Equals("power", StringComparison.OrdinalIgnoreCase)).GroupBy(x => x.SensorId))
        {
            var ordered = group.OrderBy(x => x.TimestampUtc).ToArray();
            for (var i = 1; i < ordered.Length; i++)
            {
                var a = ordered[i - 1].Unit.Equals("kW", StringComparison.OrdinalIgnoreCase) ? ordered[i - 1].Value * 1000d : ordered[i - 1].Value;
                var b = ordered[i].Unit.Equals("kW", StringComparison.OrdinalIgnoreCase) ? ordered[i].Value * 1000d : ordered[i].Value;
                var delta = EnergyCalculator.IntegratePowerWh(a, ordered[i - 1].TimestampUtc, b,
                    ordered[i].TimestampUtc, TimeSpan.FromMinutes(15));
                if (delta.HasValue) totalWh += delta.Value;
            }
        }
        return totalWh;
    }

    private void RenderVoltageChart()
    {
        VoltageChart.Children.Clear();
        var values = _samples.Where(x => x.Origin == MeasurementOrigin.Real && x.Quality == MeasurementQuality.Valid &&
            x.MetricId.Equals("voltage", StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.TimestampUtc).ToArray();
        if (values.Length < 2 || VoltageChart.ActualWidth < 20) return;
        var min = values.Min(x => x.Value); var max = values.Max(x => x.Value); var span = Math.Max(0.1, max - min);
        VoltageChart.Children.Add(new Polyline
        {
            Stroke = (Brush)FindResource("Workspace.chart.series.voltage"), StrokeThickness = 2,
            Points = new PointCollection(values.Select((x, i) => new Point(
                8 + i * (VoltageChart.ActualWidth - 16) / (values.Length - 1),
                VoltageChart.ActualHeight - 12 - (x.Value - min) / span * (VoltageChart.ActualHeight - 24))))
        });
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var window = new HomeEnergyAdminWindow { Owner = this };
        window.ShowDialog();
        _ = RefreshAsync();
    }
}