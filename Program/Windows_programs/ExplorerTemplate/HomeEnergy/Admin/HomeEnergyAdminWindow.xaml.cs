using System.Windows;
using System.Windows.Controls;
using ExplorerTemplate.HomeEnergy.Models;
using ExplorerTemplate.HomeEnergy.Networking;
using ExplorerTemplate.HomeEnergy.Storage;

namespace ExplorerTemplate.HomeEnergy.Admin;

public partial class HomeEnergyAdminWindow : Window
{
    private readonly HomeEnergyDataStore _store = new();
    private HomeEnergySettings _settings = new();
    private HomeEnergyDevice? _selected;

    public HomeEnergyAdminWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => { _settings = await _store.LoadSettingsAsync(); RefreshList(); };
    }

    private void RefreshList()
    {
        DevicesList.ItemsSource = null;
        DevicesList.ItemsSource = _settings.Devices;
        DevicesList.DisplayMemberPath = "Name";
    }

    private void DevicesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DevicesList.SelectedItem is not HomeEnergyDevice d) return;
        _selected = d;
        NameBox.Text = d.Name; TypeBox.SelectedIndex = d.DeviceType == "ESP8266" ? 1 : 0;
        ModeBox.SelectedIndex = d.ConnectionMode == DeviceConnectionMode.AccessPoint ? 0 : 1;
        HostBox.Text = d.Host; HttpsBox.IsChecked = d.UseHttps; PortBox.Text = d.Port.ToString();
        PathBox.Text = d.TelemetryPath; TimestampPathBox.Text = d.TimestampJsonPath;
        IntervalBox.Text = d.PollIntervalSeconds.ToString(); EnabledBox.IsChecked = d.IsEnabled;
        EnergyModeBox.SelectedIndex = d.EnergyMode switch
        {
            EnergyCalculationMode.CumulativeCounter => 0,
            EnergyCalculationMode.IntervalEnergy => 2,
            _ => 1
        };
        var voltage = d.Sensors.FirstOrDefault(x => x.MetricId == "voltage");
        VoltagePathBox.Text = voltage?.JsonPath ?? "";
        PowerPathBox.Text = d.Sensors.FirstOrDefault(x => x.MetricId == "power")?.JsonPath ?? "";
        var energyBinding = d.Sensors.FirstOrDefault(x => x.MetricId is "energy_counter" or "energy_interval");
        EnergyPathBox.Text = energyBinding?.JsonPath ?? "";
        EnergyUnitBox.SelectedIndex = string.Equals(energyBinding?.Unit, "kWh", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        VoltageMultiplierBox.Text = (voltage?.Multiplier ?? 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        VoltageOffsetBox.Text = (voltage?.Offset ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture);
        SensorsGrid.ItemsSource = d.Sensors;
        TestResult.Text = "";
    }

    private void AddSensor_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null) { TestResult.Text = "Сначала выберите контроллер."; return; }
        var sensor = new HomeEnergySensorBinding
        {
            DisplayName = "Новый датчик",
            MetricId = "custom",
            Unit = "",
            JsonPath = ""
        };
        _selected.Sensors.Add(sensor);
        SensorsGrid.ItemsSource = null;
        SensorsGrid.ItemsSource = _selected.Sensors;
    }

    private void RemoveSensor_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null || SensorsGrid.SelectedItem is not HomeEnergySensorBinding sensor) return;
        _selected.Sensors.Remove(sensor);
        SensorsGrid.ItemsSource = null;
        SensorsGrid.ItemsSource = _selected.Sensors;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        _selected = new HomeEnergyDevice { Name = "Новый контроллер" };
        _settings.Devices.Add(_selected); RefreshList(); DevicesList.SelectedItem = _selected;
    }

    private void ApplyFields()
    {
        if (_selected is null) throw new InvalidOperationException("Сначала выберите или добавьте контроллер.");
        _selected.Name = NameBox.Text.Trim();
        _selected.DeviceType = TypeBox.SelectedIndex == 1 ? "ESP8266" : "ESP32";
        _selected.ConnectionMode = ModeBox.SelectedIndex == 0 ? DeviceConnectionMode.AccessPoint : DeviceConnectionMode.HomeRouter;
        _selected.Host = HostBox.Text.Trim();
        _selected.UseHttps = HttpsBox.IsChecked == true;
        _selected.TimestampJsonPath = TimestampPathBox.Text.Trim();
        _selected.Port = int.TryParse(PortBox.Text, out var p) ? Math.Clamp(p, 1, 65535) : 80;
        _selected.TelemetryPath = string.IsNullOrWhiteSpace(PathBox.Text) ? "/" : PathBox.Text.Trim();
        _selected.PollIntervalSeconds = int.TryParse(IntervalBox.Text, out var n) ? Math.Clamp(n, 5, 3600) : 5;
        _selected.IsEnabled = EnabledBox.IsChecked == true;
        _selected.EnergyMode = EnergyModeBox.SelectedIndex switch
        {
            0 => EnergyCalculationMode.CumulativeCounter,
            2 => EnergyCalculationMode.IntervalEnergy,
            _ => EnergyCalculationMode.IntegratePower
        };
        SetBinding("voltage", "Напряжение", VoltagePathBox.Text, "V");
        SetBinding("power", "Мощность", PowerPathBox.Text, "W");
        var energyMetric = _selected.EnergyMode switch
        {
            EnergyCalculationMode.CumulativeCounter => "energy_counter",
            EnergyCalculationMode.IntervalEnergy => "energy_interval",
            _ => ""
        };
        SetBinding("energy_counter", "Счётчик энергии", energyMetric == "energy_counter" ? EnergyPathBox.Text : "",
            EnergyUnitBox.SelectedIndex == 1 ? "kWh" : "Wh");
        SetBinding("energy_interval", "Энергия за интервал", energyMetric == "energy_interval" ? EnergyPathBox.Text : "",
            EnergyUnitBox.SelectedIndex == 1 ? "kWh" : "Wh");
        var voltageBinding = _selected.Sensors.FirstOrDefault(x => x.MetricId == "voltage");
        if (voltageBinding is not null)
        {
            voltageBinding.Multiplier = double.TryParse(VoltageMultiplierBox.Text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var multiplier) ? multiplier : 1;
            voltageBinding.Offset = double.TryParse(VoltageOffsetBox.Text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var offset) ? offset : 0;
        }
    }

    private void SetBinding(string metric, string title, string path, string unit)
    {
        var item = _selected!.Sensors.FirstOrDefault(x => x.MetricId == metric);
        if (string.IsNullOrWhiteSpace(path)) { if (item is not null) _selected.Sensors.Remove(item); return; }
        if (item is null) { item = new HomeEnergySensorBinding { MetricId = metric, DisplayName = title, Unit = unit }; _selected.Sensors.Add(item); }
        item.JsonPath = path.Trim(); item.Unit = unit;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SensorsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            SensorsGrid.CommitEdit(DataGridEditingUnit.Row, true);
            ApplyFields();
            await _store.SaveSettingsAsync(_settings);
            RefreshList();
            TestResult.Text = "Настройки сохранены.";
        }
        catch (Exception ex) { TestResult.Text = ex.Message; }
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ApplyFields();
            if (string.IsNullOrWhiteSpace(_selected!.Host)) throw new InvalidOperationException("Укажите IP-адрес или имя устройства.");
            var ok = await new HttpJsonTelemetryTransport().TestConnectionAsync(_selected, CancellationToken.None);
            TestResult.Text = ok ? "Устройство отвечает по HTTP." : "Устройство вернуло ошибку HTTP.";
        }
        catch (Exception ex) { TestResult.Text = $"Ошибка связи: {ex.Message}"; }
    }
}