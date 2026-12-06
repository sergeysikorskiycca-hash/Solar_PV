using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using SolarPowerPlant;
using SolarPowerPlant.Connections.Core;
using SolarPowerPlant.Connections.Protocol;
using SolarPowerPlant.Connections.Transports.USB;
using SolarPowerPlant.Connections.Transports.WiFi;

namespace SolarPowerPlant.Connections;

public sealed class ConnectionWindow : Window
{
    private readonly RadioButton _automaticMode;
    private readonly RadioButton _manualMode;
    private readonly ComboBox _portList;
    private readonly TextBlock _status;
    private readonly TextBlock _deviceDetails;
    private readonly TextBlock _connectionState;
    private readonly Ellipse _connectionLamp;
    private readonly Button _connectButton;
    private readonly Button _disconnectButton;
    private readonly ComboBox _wifiDeviceList;
    private readonly Button _wifiDiscoverButton;
    private readonly Button _wifiConnectButton;
    private readonly string _settingsPath;
    private readonly DispatcherTimer _deviceScanTimer;
    private readonly DispatcherTimer _readTimer;
    private IReadOnlyList<UsbSerialPortInfo> _ports = [];
    private ConnectionSettings _settings = new();
    private UsbSerialConnection? _connection;
    private WifiTcpConnection? _wifiConnection;
    private readonly WifiDiscoveryClient _wifiDiscovery = new();
    private IReadOnlyList<WifiDeviceAdvertisement> _wifiDevices = [];
    private string? _activeEndpoint;
    private string? _expectedDeviceId;
    private long _outgoingSequence;
    private readonly ProtocolFrameReader _protocolReader = new();
    private long _receivedBytes;
    private bool _allowClose;

    public ConnectionWindow()
    {
        Title = "Подключение контроллера";
        Width = 600;
        Height = 560;
        MinWidth = 600;
        MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("SystemWindowBackground");
        Foreground = (Brush)Application.Current.FindResource("SystemWindowText");

        _settingsPath = System.IO.Path.Combine(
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

        _wifiDeviceList = new ComboBox
        {
            MinHeight = 30,
            DisplayMemberPath = nameof(WifiDeviceAdvertisement.DisplayName),
            Margin = new Thickness(0, 0, 0, 8)
        };
        _wifiDiscoverButton = new Button
        {
            Content = "Найти контроллеры Wi-Fi",
            MinWidth = 170,
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 8, 0)
        };
        _wifiDiscoverButton.Click += async (_, _) => await DiscoverWifiDevicesAsync();
        _wifiConnectButton = new Button
        {
            Content = "Подключить Wi-Fi",
            MinWidth = 140,
            Padding = new Thickness(10, 5, 10, 5),
            IsEnabled = false
        };
        _wifiDeviceList.SelectionChanged += (_, _) =>
            _wifiConnectButton.IsEnabled = _wifiDeviceList.SelectedItem is WifiDeviceAdvertisement;
        _wifiConnectButton.Click += async (_, _) => await ConnectSelectedWifiDeviceAsync();

        _deviceDetails = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 8),
            Opacity = 0.85
        };
        _connectionLamp = new Ellipse
        {
            Width = 14,
            Height = 14,
            Fill = Brushes.Gray,
            Stroke = Brushes.DimGray,
            StrokeThickness = 1,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        _connectionState = new TextBlock
        {
            Text = "Порт не открыт",
            VerticalAlignment = VerticalAlignment.Center
        };
        var connectionIndicator = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 5, 0, 4)
        };
        connectionIndicator.Children.Add(_connectionLamp);
        connectionIndicator.Children.Add(_connectionState);

        _status = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0)
        };

        _connectButton = new Button
        {
            Content = "Подключиться",
            MinWidth = 120,
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 8, 0)
        };
        _connectButton.Click += (_, _) => ConnectSelectedPort();

        _disconnectButton = new Button
        {
            Content = "Отключиться",
            MinWidth = 110,
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 8, 0),
            IsEnabled = false
        };
        _disconnectButton.Click += (_, _) => Disconnect("Соединение закрыто пользователем.");

        var refreshButton = new Button
        {
            Content = "Обновить список",
            MinWidth = 120,
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 8, 0)
        };
        refreshButton.Click += (_, _) => RefreshPorts();

        var saveButton = new Button
        {
            Content = "ОК",
            MinWidth = 90,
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
        buttons.Children.Add(_connectButton);
        buttons.Children.Add(_disconnectButton);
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
        content.Children.Add(connectionIndicator);
        content.Children.Add(new TextBlock
        {
            Text = "Wi-Fi — точка доступа ESP8266 или домашний роутер",
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 12, 0, 5)
        });
        content.Children.Add(_wifiDeviceList);
        var wifiButtons = new StackPanel { Orientation = Orientation.Horizontal };
        wifiButtons.Children.Add(_wifiDiscoverButton);
        wifiButtons.Children.Add(_wifiConnectButton);
        content.Children.Add(wifiButtons);
        content.Children.Add(_status);
        content.Children.Add(buttons);

        Content = content;
        _protocolReader.FrameReceived += ProcessProtocolFrame;
        _protocolReader.FrameRejected += message => _status.Text = $"Отклонён повреждённый кадр протокола: {message}";
        LoadSettings();
        RefreshPorts();

        _deviceScanTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _deviceScanTimer.Tick += (_, _) => RefreshPortsIfChanged();
        _deviceScanTimer.Start();

        _readTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _readTimer.Tick += (_, _) => ReadAvailableData();
        Closing += (_, e) =>
        {
            if (!_allowClose)
            {
                e.Cancel = true;
                Hide();
            }
        };
        Closed += (_, _) =>
        {
            _deviceScanTimer.Stop();
            _readTimer.Stop();
            CloseConnection();
        };
    }

    public void Shutdown()
    {
        _allowClose = true;
        Close();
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

        ConnectionStatus.SetSelectedPort(_settings.SelectedPortName);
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
            EnsureConnectionStillSelected();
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
                if (_connection is null)
                    _status.Text = $"Выбран кандидат {candidate.PortName}. Нажмите «Подключиться» для проверки доступа к порту.";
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
        EnsureConnectionStillSelected();
    }

    private void RefreshPortsIfChanged()
    {
        var current = UsbPortDiscovery.GetAvailablePorts();
        if (!_ports.SequenceEqual(current))
            RefreshPorts();
    }

    private void UpdateModeControls()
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
            ConnectionStatus.SetSelectedPort(null);
            _status.Text = "Автоматический режим не выбрал порт однозначно. Переключитесь на ручной режим.";
        }
        else
        {
            _settings.SelectedPortName = candidate.PortName;
            if (_connection is null)
                _status.Text = $"Автоматически выбран кандидат {candidate.PortName}. Нажмите «Подключиться» для открытия порта.";
        }
        EnsureConnectionStillSelected();
    }

    private void ShowSelectedPort()
    {
        if (_portList.SelectedItem is not UsbSerialPortInfo port)
        {
            EnsureConnectionStillSelected();
            return;
        }

        _settings.SelectedPortName = port.PortName;
        ConnectionStatus.SetSelectedPort(port.PortName);
        _deviceDetails.Text = port.IsKnownUsbUart
            ? $"USB-UART: {port.Description}"
            : $"Устройство: {port.Description}";
        if (_connection is null)
            _status.Text = $"Выбран {port.PortName}. Для проверки доступа нажмите «Подключиться».";
        EnsureConnectionStillSelected();
    }

    private void ConnectSelectedPort()
    {
        if (_portList.SelectedItem is not UsbSerialPortInfo selected)
        {
            SystemDialog.Show(this, "Сначала выберите COM-порт.", Title,
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        CloseConnection();
        ConnectionStatus.SetDisconnected(selected.PortName);
        try
        {
            var connection = new UsbSerialConnection(selected.PortName);
            connection.Open();
            _connection = connection;
            _activeEndpoint = selected.PortName;
            _expectedDeviceId = null;
            _receivedBytes = 0;
            _protocolReader.Reset();
            _disconnectButton.IsEnabled = true;
            _connectButton.IsEnabled = false;
            _connectionLamp.Fill = Brushes.LimeGreen;
            ConnectionStatus.SetTransportConnected("USB", selected.PortName);
            _connectionState.Text = $"COM {selected.PortName} открыт — проверяется контроллер";
            connection.SendIdentificationRequest();
            _status.Text = "COM-порт открыт. Отправлен безопасный запрос идентификации; ожидается ответ ESP8266.";
            _readTimer.Start();
        }
        catch (Exception exception)
        {
            CloseConnection();
            _connectionLamp.Fill = Brushes.Firebrick;
            ConnectionStatus.SetFailed(selected.PortName);
            _connectionState.Text = "Не удалось открыть порт";
            _status.Text = $"Ошибка подключения к {selected.PortName}: {exception.Message}";
        }
    }

    private void ReadAvailableData()
    {
        if (_connection is null)
            return;

        try
        {
            var bytes = _connection.ReadAvailableBytes();
            if (bytes.Length > 0)
            {
                _receivedBytes += bytes.Length;
                _protocolReader.Append(bytes);
                if (!ConnectionStatus.DeviceIdentified)
                {
                    _connectionState.Text = $"COM {_connection.PortName} открыт — получено байт: {_receivedBytes}; ожидается идентификация";
                    _status.Text = "Данные получены. Ожидается корректный ответ контроллера с проверенной контрольной суммой.";
                }
            }
            else if (!_connection.IsOpen)
            {
                Disconnect("COM-порт неожиданно закрылся.", failed: true);
            }
        }
        catch (Exception exception)
        {
            Disconnect($"Ошибка чтения COM-порта: {exception.Message}", failed: true);
        }
    }

    private async Task DiscoverWifiDevicesAsync()
    {
        _wifiDiscoverButton.IsEnabled = false;
        _status.Text = "Поиск контроллеров в текущей Wi-Fi сети...";
        try
        {
            _wifiDevices = await _wifiDiscovery.DiscoverAsync(TimeSpan.FromSeconds(3));
            _wifiDeviceList.ItemsSource = _wifiDevices;
            var preferred = _wifiDevices.FirstOrDefault(device =>
                string.Equals(device.DeviceId, _settings.PreferredDeviceId, StringComparison.Ordinal));
            _wifiDeviceList.SelectedItem = preferred ?? (_wifiDevices.Count == 1 ? _wifiDevices[0] : null);
            _status.Text = _wifiDevices.Count == 0
                ? "Контроллеры не найдены. Проверьте, что ПК подключён к точке доступа ESP8266 или той же сети, что и роутер."
                : $"Найдено контроллеров: {_wifiDevices.Count}. Выберите нужное устройство и подключитесь.";
        }
        catch (Exception exception)
        {
            _status.Text = $"Ошибка поиска Wi-Fi контроллеров: {exception.Message}";
        }
        finally
        {
            _wifiDiscoverButton.IsEnabled = true;
        }
    }

    private async Task ConnectSelectedWifiDeviceAsync()
    {
        if (_wifiDeviceList.SelectedItem is not WifiDeviceAdvertisement selected)
            return;

        CloseConnection();
        ConnectionStatus.SetDisconnected(selected.Address.ToString());
        var connection = new WifiTcpConnection(selected.Address, selected.TcpPort);
        try
        {
            await connection.ConnectAsync();
            _wifiConnection = connection;
            _activeEndpoint = selected.Address.ToString();
            _expectedDeviceId = selected.DeviceId;
            _receivedBytes = 0;
            _protocolReader.Reset();
            connection.DataReceived += bytes => Dispatcher.BeginInvoke(new Action(() =>
            {
                _receivedBytes += bytes.Length;
                _protocolReader.Append(bytes);
                if (!ConnectionStatus.DeviceIdentified)
                    _status.Text = $"Wi-Fi канал открыт — получено байт: {_receivedBytes}; ожидается идентификация.";
            }));
            connection.ConnectionFaulted += exception => Dispatcher.BeginInvoke(new Action(() =>
                Disconnect($"Потеряно Wi-Fi соединение: {exception.Message}", failed: true)));

            ConnectionStatus.SetTransportConnected("Wi-Fi", selected.Address.ToString());
            _disconnectButton.IsEnabled = true;
            _connectButton.IsEnabled = false;
            _connectionLamp.Fill = Brushes.LimeGreen;

            using var payload = JsonDocument.Parse("{}");
            var request = ProtocolFrame.Create("IDENTIFY", "broadcast",
                Interlocked.Increment(ref _outgoingSequence), payload.RootElement);
            await connection.SendAsync(ProtocolFrameCodec.Encode(request));
            _connectionState.Text = $"Wi-Fi канал открыт: {selected.Address}; проверяется контроллер";
            _status.Text = "Отправлен безопасный запрос идентификации по Wi-Fi. Ожидается ответ контроллера.";
        }
        catch (Exception exception)
        {
            await connection.DisposeAsync();
            _wifiConnection = null;
            _activeEndpoint = null;
            _expectedDeviceId = null;
            _disconnectButton.IsEnabled = false;
            _connectButton.IsEnabled = true;
            _connectionLamp.Fill = Brushes.Firebrick;
            ConnectionStatus.SetFailed(selected.Address.ToString());
            _connectionState.Text = "Не удалось подключиться по Wi-Fi";
            _status.Text = $"Ошибка Wi-Fi подключения: {exception.Message}";
        }
    }

    private void ProcessProtocolFrame(ProtocolFrame frame)
    {
        if (_expectedDeviceId is not null
            && !string.Equals(frame.DeviceId, _expectedDeviceId, StringComparison.Ordinal))
        {
            _status.Text = "Получен кадр от другого контроллера; данные проигнорированы.";
            return;
        }

        if (frame.Type == "IDENTIFICATION_RESPONSE")
        {
            var model = frame.Payload.TryGetProperty("model", out var modelValue)
                ? modelValue.GetString() ?? "неизвестная модель"
                : "неизвестная модель";
            var firmware = frame.Payload.TryGetProperty("firmware_version", out var firmwareValue)
                ? firmwareValue.GetString() ?? "неизвестно"
                : "неизвестно";
            ConnectionStatus.SetDeviceIdentity(frame.DeviceId, model, firmware);
            _connectionState.Text = $"Контроллер подтверждён: {model}, прошивка {firmware}";
            _status.Text = $"Идентификация подтверждена. Устройство: {frame.DeviceId}; протокол v{frame.Version}.";
        }
        else if (frame.Type == "TIME"
            && frame.Payload.TryGetProperty("source", out var sourceValue)
            && sourceValue.GetString() == "DS3231"
            && frame.Payload.TryGetProperty("quality", out var qualityValue)
            && qualityValue.GetString() == "valid"
            && frame.Payload.TryGetProperty("rtc_utc", out var timeValue)
            && DateTimeOffset.TryParse(timeValue.GetString(), out var rtcTime))
        {
            ConnectionStatus.SetDeviceTime(rtcTime);
            _status.Text = "Получено время непосредственно от RTC DS3231.";
        }
        else if (frame.Type == "DEVICE_STATUS")
        {
            _status.Text = "Получено состояние контроллера.";
        }
    }

    private void EnsureConnectionStillSelected()
    {
        if (_connection is null)
            return;

        var selectedName = (_portList.SelectedItem as UsbSerialPortInfo)?.PortName;
        var stillPresent = _ports.Any(port =>
            string.Equals(port.PortName, _connection.PortName, StringComparison.OrdinalIgnoreCase));
        if (!stillPresent || !string.Equals(selectedName, _connection.PortName, StringComparison.OrdinalIgnoreCase))
            Disconnect("Выбранный порт изменился или исчез. Соединение закрыто.");
    }

    private void Disconnect(string message, bool failed = false)
    {
        var portName = _activeEndpoint
            ?? (_portList.SelectedItem as UsbSerialPortInfo)?.PortName
            ?? _settings.SelectedPortName;
        CloseConnection();
        if (failed && !string.IsNullOrWhiteSpace(portName))
        {
            ConnectionStatus.SetFailed(portName);
            _connectionLamp.Fill = Brushes.Firebrick;
            _connectionState.Text = "Ошибка соединения или чтения";
        }
        else
        {
            ConnectionStatus.SetDisconnected(portName);
            _connectionLamp.Fill = Brushes.Gray;
            _connectionState.Text = "Порт не открыт";
        }
        _status.Text = message;
    }

    private void CloseConnection()
    {
        _readTimer?.Stop();
        _connection?.Dispose();
        _connection = null;
        if (_wifiConnection is not null)
        {
            var wifi = _wifiConnection;
            _wifiConnection = null;
            wifi.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        _activeEndpoint = null;
        _expectedDeviceId = null;
        _protocolReader.Reset();
        _disconnectButton.IsEnabled = false;
        _connectButton.IsEnabled = true;
    }

    private void SaveSelection()
    {
        var wifiDevice = _wifiDeviceList.SelectedItem as WifiDeviceAdvertisement;
        var usbPort = _portList.SelectedItem as UsbSerialPortInfo;
        if (wifiDevice is not null)
        {
            _settings.Transport = PreferredTransport.WiFi;
            _settings.SelectedPortName = null;
            if (ConnectionStatus.State != ConnectionIndicatorState.Connected)
                ConnectionStatus.SetSelectedPort(null);
            _settings.PreferredDeviceId = wifiDevice.DeviceId;
            _settings.LastKnownDeviceAddress = wifiDevice.Address.ToString();
            _settings.WifiTcpPort = wifiDevice.TcpPort;
        }
        else if (usbPort is not null)
        {
            _settings.Transport = PreferredTransport.UsbService;
            _settings.Mode = _automaticMode.IsChecked == true
                ? PortSelectionMode.Automatic
                : PortSelectionMode.Manual;
            _settings.SelectedPortName = usbPort.PortName;
            ConnectionStatus.SetSelectedPort(usbPort.PortName);
        }
        else
        {
            SystemDialog.Show(this, "Сначала выберите COM-порт или найденный Wi-Fi контроллер.", Title,
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_settingsPath)!);
            var json = JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true });
            var temporaryPath = _settingsPath + ".tmp";
            File.WriteAllText(temporaryPath, json);
            File.Move(temporaryPath, _settingsPath, true);

            _status.Text = wifiDevice is not null
                ? $"Сохранено Wi-Fi устройство: {wifiDevice.DeviceId} ({wifiDevice.Address})."
                : $"Сохранено: {_settings.Mode switch
                {
                    PortSelectionMode.Automatic => "автоматический режим",
                    _ => "ручной режим"
                }}, {usbPort!.PortName}.";
            Hide();
        }
        catch (Exception exception)
        {
            SystemDialog.Show(this, "Не удалось сохранить настройки подключения:" +
                Environment.NewLine + exception.Message, Title,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
