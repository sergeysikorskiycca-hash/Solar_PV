using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SolarPowerPlant;
using SolarPowerPlant.Connections.Core;
using SolarPowerPlant.Connections.Transports.USB;

namespace SolarPowerPlant.Connections;

public sealed class ConnectionWindow : Window
{
    private readonly RadioButton _automaticMode;
    private readonly RadioButton _manualMode;
    private readonly ComboBox _portList;
    private readonly TextBlock _status;
    private readonly TextBlock _deviceDetails;
    private readonly string _settingsPath;
    private readonly DispatcherTimer _deviceScanTimer;
    private IReadOnlyList<UsbSerialPortInfo> _ports = [];
    private ConnectionSettings _settings = new();

    public ConnectionWindow()
    {
        Title = "Подключение контроллера";
        Width = 560;
        Height = 330;
        MinWidth = 500;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("SystemWindowBackground");
        Foreground = (Brush)Application.Current.FindResource("SystemWindowText");

        _settingsPath = Path.Combine(
            UpdaterService.DataDirectory, "Connections", "connection-settings.json");

        _automaticMode = new RadioButton
        {
            Content = "Автоматически находить контроллер",
            Margin = new Thickness(0, 0, 0, 8)
        };
        _manualMode = new RadioButton
        {
            Content = "Выбирать COM-порт вручную",
            Margin = new Thickness(0, 0, 0, 10)
        };
        _automaticMode.Checked += (_, _) => UpdateModeControls();
        _manualMode.Checked += (_, _) => UpdateModeControls();

        _portList = new ComboBox
        {
            MinHeight = 30,
            DisplayMemberPath = nameof(UsbSerialPortInfo.DisplayName),
            Margin = new Thickness(0, 0, 0, 8)
        };
        _portList.SelectionChanged += (_, _) => ShowSelectedPort();

        _deviceDetails = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 8),
            Opacity = 0.85
        };
        _status = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0)
        };

        var refreshButton = new Button
        {
            Content = "Обновить список",
            MinWidth = 130,
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 8, 0)
        };
        refreshButton.Click += (_, _) => RefreshPorts();

        var saveButton = new Button
        {
            Content = "Сохранить выбор",
            MinWidth = 130,
            Padding = new Thickness(10, 5, 10, 5),
            IsDefault = true
        };
        saveButton.Click += (_, _) => SaveSelection();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0)
        };
        buttons.Children.Add(refreshButton);
        buttons.Children.Add(saveButton);

        var content = new StackPanel { Margin = new Thickness(18) };
        content.Children.Add(new TextBlock
        {
            Text = "Способ выбора устройства",
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 10)
        });
        content.Children.Add(_automaticMode);
        content.Children.Add(_manualMode);
        content.Children.Add(new TextBlock { Text = "Доступные последовательные порты", Margin = new Thickness(0, 2, 0, 5) });
        content.Children.Add(_portList);
        content.Children.Add(_deviceDetails);
        content.Children.Add(_status);
        content.Children.Add(buttons);

        Content = content;
        LoadSettings();
        RefreshPorts();
        _deviceScanTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _deviceScanTimer.Tick += (_, _) => RefreshPortsIfChanged();
        _deviceScanTimer.Start();
        Closed += (_, _) => _deviceScanTimer.Stop();
    }

    private void LoadSettings()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var loaded = JsonSerializer.Deserialize<ConnectionSettings>(
                    File.ReadAllText(_settingsPath));
                if (loaded is not null)
                    _settings = loaded;
            }
        }
        catch
        {
            _settings = new ConnectionSettings();
            _status.Text = "Не удалось прочитать сохранённые настройки. Используются настройки по умолчанию.";
        }

        _automaticMode.IsChecked = _settings.Mode == PortSelectionMode.Automatic;
        _manualMode.IsChecked = _settings.Mode == PortSelectionMode.Manual;
        if (_automaticMode.IsChecked != true && _manualMode.IsChecked != true)
            _automaticMode.IsChecked = true;
        UpdateModeControls();
    }

    private void RefreshPorts()
    {
        var previousPort = _settings.SelectedPortName;
        _ports = UsbPortDiscovery.GetAvailablePorts();
        _portList.ItemsSource = _ports;

        if (_ports.Count == 0)
        {
            _portList.SelectedItem = null;
            _deviceDetails.Text = "Windows не обнаружила доступных COM-портов.";
            _status.Text = "Подключите Wemos D1 mini кабелем USB и обновите список.";
            UpdateModeControls();
            return;
        }

        if (_automaticMode.IsChecked == true)
        {
            var knownAdapters = _ports.Where(port => port.IsKnownUsbUart).ToArray();
            UsbSerialPortInfo? candidate = knownAdapters.Length == 1
                ? knownAdapters[0]
                : knownAdapters.Length == 0 && _ports.Count == 1
                    ? _ports[0]
                    : null;

            _portList.SelectedItem = candidate;
            if (candidate is null)
            {
                _deviceDetails.Text = knownAdapters.Length > 1
                    ? "Найдено несколько USB-UART адаптеров. Для однозначного выбора используйте ручной режим."
                    : "Найдены COM-порты, но тип USB-адаптера не удалось определить однозначно.";
                _status.Text = "Автоматический режим ожидает однозначного кандидата. Контроллер ещё не проверен протоколом.";
            }
            else
            {
                _settings.SelectedPortName = candidate.PortName;
                _deviceDetails.Text = candidate.IsKnownUsbUart
                    ? $"Обнаружен USB-UART адаптер: {candidate.Description}"
                    : "Обнаружен единственный COM-порт; тип устройства пока не подтверждён.";
                _status.Text = $"Выбран кандидат {candidate.PortName}. Это ещё не подтверждает связь с ESP8266.";
            }
        }
        else
        {
            var saved = _ports.FirstOrDefault(port =>
                string.Equals(port.PortName, previousPort, StringComparison.OrdinalIgnoreCase));
            var selected = saved ?? (string.IsNullOrWhiteSpace(previousPort) ? _ports[0] : null);
            _portList.SelectedItem = selected;
            if (selected is null)
            {
                _deviceDetails.Text = $"Сохранённый порт {previousPort} сейчас недоступен. Выберите новый порт вручную.";
                _status.Text = "Ручной выбор сохранён; подключение не установлено.";
            }
            else
            {
                ShowSelectedPort();
            }
        }

        UpdateModeControls();
    }

    private void RefreshPortsIfChanged()\n    {\n        if (_automaticMode.IsChecked != true)\n            return;\n\n        var current = UsbPortDiscovery.GetAvailablePorts();\n        if (_ports.SequenceEqual(current))\n            return;\n\n        RefreshPorts();\n    }\n\n    private void UpdateModeControls()
    {
        var manual = _manualMode.IsChecked == true;
        _portList.IsEnabled = manual;
        if (manual || _ports.Count == 0)
            return;

        var knownAdapters = _ports.Where(port => port.IsKnownUsbUart).ToArray();
        UsbSerialPortInfo? candidate = knownAdapters.Length == 1
            ? knownAdapters[0]
            : knownAdapters.Length == 0 && _ports.Count == 1
                ? _ports[0]
                : null;

        _portList.SelectedItem = candidate;
        if (candidate is null)
        {
            _settings.SelectedPortName = null;
            _status.Text = "Автоматический режим не выбрал порт однозначно. Переключитесь на ручной режим.";
        }
        else
        {
            _settings.SelectedPortName = candidate.PortName;
            _status.Text = $"Автоматически выбран кандидат {candidate.PortName}. Идентификация ESP8266 по протоколу ещё не выполнена.";
        }
    }

    private void ShowSelectedPort()
    {
        if (_portList.SelectedItem is not UsbSerialPortInfo port)
            return;

        _settings.SelectedPortName = port.PortName;
        _deviceDetails.Text = port.IsKnownUsbUart
            ? $"USB-UART: {port.Description}"
            : $"Устройство: {port.Description}";
        _status.Text = $"Выбран {port.PortName}. Фактическое соединение будет проверено после установки прошивки протокола.";
    }

    private void SaveSelection()
    {
        if (_manualMode.IsChecked == true && _portList.SelectedItem is not UsbSerialPortInfo)
        {
            SystemDialog.Show(this, "Выберите COM-порт из списка.", Title,
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_automaticMode.IsChecked == true && _portList.SelectedItem is not UsbSerialPortInfo)
        {
            SystemDialog.Show(this, "Автоматически определить подходящий порт пока не удалось. Выберите его вручную.",
                Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _settings.Mode = _automaticMode.IsChecked == true
            ? PortSelectionMode.Automatic
            : PortSelectionMode.Manual;
        if (_portList.SelectedItem is UsbSerialPortInfo selected)
            _settings.SelectedPortName = selected.PortName;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            var json = JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true });
            var temporaryPath = _settingsPath + ".tmp";
            File.WriteAllText(temporaryPath, json);
            File.Move(temporaryPath, _settingsPath, true);

            _status.Text = $"Сохранено: {_settings.Mode switch
            {
                PortSelectionMode.Automatic => "автоматический режим",
                _ => "ручной режим"
            }}, {_settings.SelectedPortName}. Физическое соединение пока не открывается.";
        }
        catch (Exception exception)
        {
            SystemDialog.Show(this, "Не удалось сохранить настройки подключения:" +
                Environment.NewLine + exception.Message, Title,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
