using System.IO;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using SolarPowerPlant;
using SolarPowerPlant.Connections.Core;
using SolarPowerPlant.Connections.Devices.ESP8266;
using SolarPowerPlant.Connections.Protocol;
using SolarPowerPlant.Connections.Transports.USB;
using SolarPowerPlant.Connections.Transports.WiFi;

namespace SolarPowerPlant.Connections;

public sealed class ConnectionWindow : Window
{
    private readonly RadioButton _automaticMode;
    private readonly RadioButton _manualMode;
    private readonly ComboBox _portList;
    private readonly TextBox _status;
    private readonly TextBox _deviceDetails;
    private readonly TextBox _connectionState;
    private readonly Ellipse _connectionLamp;
    private readonly Button _connectButton;
    private readonly Button _disconnectButton;
    private readonly ComboBox _wifiDeviceList;
    private readonly Button _wifiDiscoverButton;
    private readonly Button _wifiConnectButton;
    private readonly string _settingsPath;
    private readonly DispatcherTimer _deviceScanTimer;
    private IReadOnlyList<UsbSerialPortInfo> _ports = [];
    private ConnectionSettings _settings = new();
    private UsbSerialConnection? _connection;
    private readonly WifiDiscoveryClient _wifiDiscovery = new();
    private IReadOnlyList<WifiDeviceAdvertisement> _wifiDevices = [];
    private string? _activeEndpoint;
    private string? _expectedDeviceId;
    private ConnectionManager? _connectionManager;
    private bool _allowClose;
    private TaskCompletionSource<bool>? _identificationCompletion;

    public event Action<ProtocolFrame>? ProtocolFrameObserved;
    public event Action<ProtocolFrame>? ProtocolFrameSent;
    public event Action<string>? DiagnosticObserved;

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
        _automaticMode.Checked += (_, _) => { UpdateModeControls(); PersistPreferences(); };
        _manualMode.Checked += (_, _) => { UpdateModeControls(); PersistPreferences(); };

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

        _deviceDetails = CreateCopyableTextBox();
        _deviceDetails.Margin = new Thickness(0, 2, 0, 8);
        _deviceDetails.Opacity = 0.85;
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
        _connectionState = CreateCopyableTextBox("Порт не открыт");
        _connectionState.VerticalAlignment = VerticalAlignment.Center;
        _connectionState.Margin = new Thickness(0, 0, 0, 0);
        var connectionIndicator = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 5, 0, 4)
        };
        connectionIndicator.Children.Add(_connectionLamp);
        connectionIndicator.Children.Add(_connectionState);

        _status = CreateCopyableTextBox();
        _status.Margin = new Thickness(0, 6, 0, 0);
        _status.MinHeight = 38;

        _connectButton = new Button
        {
            Content = "Подключиться",
            MinWidth = 120,
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 8, 0)
        };
        _connectButton.Click += async (_, _) => await ConnectSelectedPortAsync();

        _disconnectButton = new Button
        {
            Content = "Отключиться",
            MinWidth = 110,
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 8, 0),
            IsEnabled = false
        };
        _disconnectButton.Click += async (_, _) => await DisconnectAsync("Соединение закрыто пользователем.");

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
        LoadSettings();
        RefreshPorts();

        _deviceScanTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _deviceScanTimer.Tick += (_, _) => RefreshPortsIfChanged();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                RefreshPortsIfChanged();
                _deviceScanTimer.Start();
            }
            else
            {
                _deviceScanTimer.Stop();
            }
        };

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
            _ = CloseConnectionAsync();
        };
    }

    public void Shutdown()
    {
        _allowClose = true;
        Close();
    }

    private static TextBox CreateCopyableTextBox(string text = "")
    {
        var textBox = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            IsReadOnlyCaretVisible = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            IsTabStop = true,
            Focusable = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };

        var menu = new ContextMenu();
        var copyItem = new MenuItem { Header = "Копировать" };
        copyItem.Click += (_, _) =>
        {
            if (textBox.SelectionLength == 0)
                textBox.SelectAll();
            textBox.Copy();
        };
        var selectAllItem = new MenuItem { Header = "Выделить всё" };
        selectAllItem.Click += (_, _) => textBox.SelectAll();
        menu.Items.Add(copyItem);
        menu.Items.Add(selectAllItem);
        textBox.ContextMenu = menu;
        return textBox;
    }

    public async Task SetGatewayLinkEnabledAsync(bool enabled)
    {
        if (_connectionManager is null || !ConnectionStatus.DeviceIdentified)
            throw new InvalidOperationException("Сначала подключитесь к коммутатору.");

        var payload = JsonSerializer.SerializeToElement(new
        {
            command = "GATEWAY_LINK_CONTROL",
            enabled
        });
        var frame = _connectionManager.CreateCommandFrame(payload);
        var response = await SendCommandAndWaitAsync(frame, "RESPONSE", TimeSpan.FromSeconds(5));
        EnsureCommandSucceeded(response, "Коммутатор не подтвердил переключение связи с Gateway.");

        ConnectionStatus.SetGatewayCommunicationEnabled(enabled);
        ConnectionStatus.SetGatewayLinkState(enabled ? DeviceLinkState.Waiting : DeviceLinkState.Disabled);
    }

    public async Task SetSensorLinkEnabledAsync(int sensorId, bool enabled)
    {
        if (sensorId is < 1 or > 2)
            throw new ArgumentOutOfRangeException(nameof(sensorId));
        if (_connectionManager is null || !ConnectionStatus.DeviceIdentified)
            throw new InvalidOperationException("Сначала подключитесь к коммутатору.");

        var payload = JsonSerializer.SerializeToElement(new
        {
            command = "SENSOR_LINK_CONTROL",
            sensor_id = sensorId,
            enabled
        });
        var frame = _connectionManager.CreateCommandFrame(payload);
        var response = await SendCommandAndWaitAsync(frame, "GATEWAY_RESPONSE", TimeSpan.FromSeconds(8));
        EnsureCommandSucceeded(response, "Датчик не подтвердил переключение связи.");

        ConnectionStatus.SetSensorLinkState(sensorId,
            enabled ? DeviceLinkState.Waiting : DeviceLinkState.Disabled);
    }

    private async Task<ProtocolFrame> SendCommandAndWaitAsync(
        ProtocolFrame frame, string expectedResponseType, TimeSpan timeout)
    {
        var completion = new TaskCompletionSource<ProtocolFrame>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        void Observe(ProtocolFrame observed)
        {
            if (!observed.Payload.TryGetProperty("request_id", out var requestIdValue)
                || requestIdValue.ValueKind != System.Text.Json.JsonValueKind.String
                || !string.Equals(requestIdValue.GetString(), frame.MessageId, StringComparison.Ordinal))
                return;

            if (observed.Type == expectedResponseType)
            {
                completion.TrySetResult(observed);
                return;
            }

            if (observed.Type == "RESPONSE"
                && observed.Payload.TryGetProperty("result", out var resultValue)
                && resultValue.ValueKind == System.Text.Json.JsonValueKind.String
                && resultValue.GetString() != "success")
                completion.TrySetResult(observed);
        }

        ProtocolFrameObserved += Observe;
        try
        {
            await SendProtocolFrameAsync(frame);
            return await completion.Task.WaitAsync(timeout);
        }
        finally
        {
            ProtocolFrameObserved -= Observe;
        }
    }

    private static void EnsureCommandSucceeded(ProtocolFrame response, string fallbackMessage)
    {
        var success = response.Payload.TryGetProperty("result", out var resultValue)
            && resultValue.ValueKind == System.Text.Json.JsonValueKind.String
            && resultValue.GetString() == "success";
        if (success)
            return;

        var message = response.Payload.TryGetProperty("message", out var messageValue)
            && messageValue.ValueKind == System.Text.Json.JsonValueKind.String
            ? messageValue.GetString()
            : null;
        throw new InvalidOperationException(string.IsNullOrWhiteSpace(message) ? fallbackMessage : message);
    }

    public ProtocolFrame CreateGatewayPingFrame()
    {
        if (_connectionManager is null || !ConnectionStatus.DeviceIdentified)
            throw new InvalidOperationException("Сначала подключитесь и дождитесь идентификации коммутатора.");

        var payload = JsonSerializer.SerializeToElement(new { command = "PING" });
        return _connectionManager.CreateCommandFrame(payload);
    }

    public void ReportDiagnostic(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        if (Dispatcher.CheckAccess())
            DiagnosticObserved?.Invoke(message);
        else
            Dispatcher.BeginInvoke(new Action(() => DiagnosticObserved?.Invoke(message)));
    }

    public ProtocolFrame CreateRtcSetFrame(DateTimeOffset utcTime)
    {
        if (_connectionManager is null)
            throw new InvalidOperationException("Контроллер не подключён.");
        var utcText = utcTime.ToUniversalTime().ToString(
            "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
        var payload = JsonSerializer.SerializeToElement(new { command = "RTC_SET", utc = utcText });
        return _connectionManager.CreateCommandFrame(payload);
    }

    public ProtocolFrame CreateSensorCalibrationFrame(int sensorId, double currentFactor, double voltageFactor)
    {
        if (sensorId is < 1 or > 2
            || !double.IsFinite(currentFactor) || !double.IsFinite(voltageFactor)
            || currentFactor is < 0.001 or > 99.999
            || voltageFactor is < 0.001 or > 99.999)
            throw new ArgumentOutOfRangeException(nameof(sensorId), "Некорректные параметры калибровки.");

        var payload = JsonSerializer.SerializeToElement(new
        {
            command = "SENSOR_CALIBRATION",
            sensor_id = sensorId,
            current_factor = currentFactor,
            voltage_factor = voltageFactor
        });
        if (_connectionManager is null)
            throw new InvalidOperationException("Контроллер не подключён.");
        return _connectionManager.CreateCommandFrame(payload);
    }

    public Task SendProtocolFrameAsync(ProtocolFrame frame)
    {
        if (_connectionManager is null)
            throw new InvalidOperationException("Контроллер не подключён.");
        return _connectionManager.SendFrameAsync(frame);
    }

    public async Task ToggleConnectionAsync()
    {
        if (_connectionManager is not null || _connection is not null)
        {
            await DisconnectAsync("Соединение отключено кнопкой в главном окне.");
            return;
        }

        if (_automaticMode.IsChecked == true)
            await AutoFindAndConnectAsync();
        else
            await ConnectSelectedPortAsync();
    }

    public async Task AutoFindAndConnectAsync()
    {
        _automaticMode.IsChecked = true;
        var available = UsbPortDiscovery.GetAvailablePorts();
        _ports = available;
        _portList.ItemsSource = _ports;

        if (_ports.Count == 0)
        {
            _status.Text = "Автоматический поиск: COM-порты не обнаружены. Подключите контроллер кабелем USB.";
            _deviceDetails.Text = "Поиск завершён: устройств нет.";
            return;
        }

        var candidates = _ports
            .OrderByDescending(port => port.IsKnownUsbUart)
            .ToArray();

        _connectButton.IsEnabled = false;
        _disconnectButton.IsEnabled = false;
        _status.Text = $"Автоматический поиск: проверяю {candidates.Length} COM-порт(ов)...";

        foreach (var candidate in candidates)
        {
            _portList.SelectedItem = candidate;
            _settings.SelectedPortName = candidate.PortName;
            _deviceDetails.Text = $"Проверяю {candidate.PortName}: ожидаю ответ контроллера...";
            _status.Text = $"Проверка {candidate.PortName} из {candidates.Length}.";
            _identificationCompletion = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            await ConnectSelectedPortAsync();
            if (_connectionManager is null)
                continue;

            var identified = false;
            try
            {
                identified = await _identificationCompletion.Task.WaitAsync(TimeSpan.FromSeconds(3));
            }
            catch (TimeoutException) { }

            _identificationCompletion = null;
            if (identified && ConnectionStatus.DeviceIdentified)
            {
                _settings.Transport = PreferredTransport.UsbService;
                _settings.SelectedPortName = candidate.PortName;
                _status.Text = $"Контроллер найден и подключён: {candidate.PortName}.";
                PersistPreferences();
                return;
            }

            await DisconnectAsync($"На {candidate.PortName} контроллер не ответил на запрос идентификации. Продолжаю поиск.");
        }

        _connectButton.IsEnabled = true;
        _disconnectButton.IsEnabled = false;
        _connectionLamp.Fill = Brushes.Gray;
        _connectionState.Text = "Контроллер не найден";
        _status.Text = "Автоматический поиск завершён. Совместимый контроллер не ответил ни на одном COM-порту. Проверьте кабель, питание и прошивку.";
        _deviceDetails.Text = "Ни один COM-порт не подтвердил идентификатор Solar Power Plant.";
    }

    private void PersistPreferences()
    {
        _settings.Mode = _automaticMode.IsChecked == true
            ? PortSelectionMode.Automatic
            : PortSelectionMode.Manual;
        if (_connectionManager is not null && _connection is null)
        {
            _settings.Transport = PreferredTransport.WiFi;
            _settings.SelectedPortName = null;
        }
        else if (_portList.SelectedItem is UsbSerialPortInfo selected)
        {
            _settings.Transport = PreferredTransport.UsbService;
            _settings.SelectedPortName = selected.PortName;
        }

        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_settingsPath)!);
            var json = JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true });
            var temporaryPath = _settingsPath + ".tmp";
            File.WriteAllText(temporaryPath, json);
            File.Move(temporaryPath, _settingsPath, true);
        }
        catch (Exception exception)
        {
            _status.Text = $"Не удалось сохранить режим подключения: {exception.Message}";
        }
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
        PersistPreferences();
        _deviceDetails.Text = port.IsKnownUsbUart
            ? $"USB-UART: {port.Description}"
            : $"Устройство: {port.Description}";
        if (_connection is null)
            _status.Text = $"Выбран {port.PortName}. Для проверки доступа нажмите «Подключиться».";
        EnsureConnectionStillSelected();
    }

    private async Task ConnectSelectedPortAsync()
    {
        if (_portList.SelectedItem is not UsbSerialPortInfo selected)
        {
            SystemDialog.Show(this, "Сначала выберите COM-порт.", Title,
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        await CloseConnectionAsync();
        ConnectionStatus.SetDisconnected(selected.PortName);
        var connection = new UsbSerialConnection(selected.PortName);
        var manager = new ConnectionManager(connection);
        manager.FrameReceived += frame => Dispatcher.BeginInvoke(new Action(() => ProcessProtocolFrame(frame)));
        manager.FrameSent += frame => Dispatcher.BeginInvoke(new Action(() => ProtocolFrameSent?.Invoke(frame)));
        manager.Diagnostic += message => Dispatcher.BeginInvoke(new Action(() =>
        {
            _status.Text = $"Отклонён кадр протокола: {message}";
            DiagnosticObserved?.Invoke("Ошибка протокола: " + message);
        }));
        manager.ConnectionFaulted += exception => Dispatcher.BeginInvoke(new Action(() =>
        {
            DiagnosticObserved?.Invoke("Ошибка USB транспорта: " + exception.Message);
            _ = DisconnectAsync($"Ошибка USB транспорта: {exception.Message}", failed: true);
        }));

        _connection = connection;
        _connectionManager = manager;
        _activeEndpoint = selected.PortName;
        _expectedDeviceId = null;
        try
        {
            ConnectionStatus.SetTransportConnected("USB", selected.PortName);
            await manager.ConnectAsync();
            _disconnectButton.IsEnabled = true;
            _connectButton.IsEnabled = false;
            _connectionLamp.Fill = Brushes.LimeGreen;
            _connectionState.Text = $"COM {selected.PortName} открыт — проверяется контроллер";
            _status.Text = "COM-порт открыт на скорости 115200 бод. Отправлен запрос идентификации; ожидается ответ ESP8266.";
        }
        catch (Exception exception)
        {
            await manager.DisposeAsync();
            _connectionManager = null;
            _connection = null;
            _activeEndpoint = null;
            _disconnectButton.IsEnabled = false;
            _connectButton.IsEnabled = true;
            _connectionLamp.Fill = Brushes.Firebrick;
            ConnectionStatus.SetFailed(selected.PortName);
            _connectionState.Text = "Не удалось открыть или проверить COM-порт";
            _status.Text = $"Ошибка подключения к {selected.PortName}: {exception.Message}";
        }
    }


    public async Task AutoConnectOnStartupAsync()
    {
        if (_connectionManager is not null || _connection is not null)
            return;

        _automaticMode.IsChecked = true;
        _status.Text = "Автоподключение: проверяю Wi-Fi соединение с коммутатором...";

        try
        {
            // Сначала проверяем сеть, к которой Windows уже подключена.
            var devices = await _wifiDiscovery.DiscoverAsync(TimeSpan.FromSeconds(3));
            if (await TryConnectDiscoveredWifiDeviceAsync(devices))
                return;

            // Если коммутатор не найден, ищем его собственную точку доступа.
            var accessPoints = await WindowsWifiNetworkClient.FindSolarPowerPlantAccessPointsAsync();
            var accessPoint = SelectPreferredAccessPoint(accessPoints);
            if (accessPoint is not null)
            {
                var connected = await WindowsWifiNetworkClient.IsConnectedToAsync(accessPoint);
                if (!connected)
                    connected = await WindowsWifiNetworkClient.ConnectUsingSavedProfileAsync(
                        accessPoint, TimeSpan.FromSeconds(12));

                if (!connected)
                {
                    var passwordDialog = new WifiPasswordDialog(accessPoint) { Owner = Application.Current.MainWindow };
                    if (passwordDialog.ShowDialog() == true)
                    {
                        _status.Text = $"Подключаю Windows к сети {accessPoint}...";
                        connected = await WindowsWifiNetworkClient.ConnectWithPasswordAsync(
                            accessPoint, passwordDialog.Password, TimeSpan.FromSeconds(20));
                    }
                }

                if (connected)
                {
                    _status.Text = $"Windows подключена к {accessPoint}. Ищу коммутатор...";
                    await Task.Delay(TimeSpan.FromSeconds(2));
                    devices = await _wifiDiscovery.DiscoverAsync(TimeSpan.FromSeconds(5));
                    if (await TryConnectDiscoveredWifiDeviceAsync(devices))
                        return;
                }
                else
                {
                    _status.Text = $"Не удалось подключиться к сети {accessPoint}. Перехожу к поиску по USB.";
                }
            }
            else
            {
                _status.Text = "Точка доступа коммутатора не найдена. Перехожу к поиску по USB.";
            }
        }
        catch (Exception exception)
        {
            _status.Text = $"Автоподключение по Wi-Fi не удалось: {exception.Message}. Проверяю USB...";
        }

        try
        {
            await AutoFindAndConnectAsync();
        }
        catch (Exception exception)
        {
            _status.Text = $"Автоматический поиск подключения завершился ошибкой: {exception.Message}";
        }
    }

    private string? SelectPreferredAccessPoint(IReadOnlyList<string> accessPoints)
    {
        if (accessPoints.Count == 0)
            return null;

        var preferredId = _settings.PreferredDeviceId;
        if (!string.IsNullOrWhiteSpace(preferredId)
            && preferredId.StartsWith("spp-", StringComparison.OrdinalIgnoreCase))
        {
            var suffix = preferredId[4..];
            var matching = accessPoints.FirstOrDefault(name =>
                name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
            if (matching is not null)
                return matching;
        }

        return accessPoints.Count == 1 ? accessPoints[0] : null;
    }

    private async Task<bool> TryConnectDiscoveredWifiDeviceAsync(
        IReadOnlyList<WifiDeviceAdvertisement> devices)
    {
        if (devices.Count == 0)
            return false;

        var selected = devices.FirstOrDefault(device =>
            string.Equals(device.DeviceId, _settings.PreferredDeviceId, StringComparison.Ordinal))
            ?? (devices.Count == 1 ? devices[0] : null);
        if (selected is null)
        {
            _status.Text = $"В сети найдено несколько контроллеров ({devices.Count}), но нужный коммутатор не выбран.";
            return false;
        }

        _wifiDevices = devices;
        _wifiDeviceList.ItemsSource = _wifiDevices;
        _wifiDeviceList.SelectedItem = selected;
        _identificationCompletion = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        await ConnectSelectedWifiDeviceAsync();
        if (_connectionManager is null)
        {
            _identificationCompletion = null;
            return false;
        }

        var identified = false;
        try
        {
            identified = await _identificationCompletion.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException) { }
        finally
        {
            _identificationCompletion = null;
        }

        if (!identified || !ConnectionStatus.DeviceIdentified)
        {
            await DisconnectAsync("Коммутатор не подтвердил идентификацию по Wi-Fi. Проверяю следующий способ подключения.");
            return false;
        }

        _settings.Transport = PreferredTransport.WiFi;
        _settings.PreferredDeviceId = selected.DeviceId;
        _settings.LastKnownDeviceAddress = selected.Address.ToString();
        _settings.WifiTcpPort = selected.TcpPort;
        _settings.SelectedPortName = null;
        PersistPreferences();
        _status.Text = $"Автоматическое подключение выполнено: коммутатор {selected.DeviceId} по Wi-Fi.";
        return true;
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

        await CloseConnectionAsync();
        ConnectionStatus.SetDisconnected(selected.Address.ToString());
        var connection = new WifiTcpConnection(selected.Address, selected.TcpPort);
        var manager = new ConnectionManager(connection);
        manager.FrameReceived += frame => Dispatcher.BeginInvoke(new Action(() => ProcessProtocolFrame(frame)));
        manager.FrameSent += frame => Dispatcher.BeginInvoke(new Action(() => ProtocolFrameSent?.Invoke(frame)));
        manager.Diagnostic += message => Dispatcher.BeginInvoke(new Action(() =>
        {
            _status.Text = $"Отклонён кадр протокола: {message}";
            DiagnosticObserved?.Invoke("Ошибка протокола: " + message);
        }));
        manager.ConnectionFaulted += exception => Dispatcher.BeginInvoke(new Action(() =>
        {
            DiagnosticObserved?.Invoke("Потеряно Wi-Fi соединение: " + exception.Message);
            _ = DisconnectAsync($"Потеряно Wi-Fi соединение: {exception.Message}", failed: true);
        }));

        _connectionManager = manager;
        _activeEndpoint = selected.Address.ToString();
        _expectedDeviceId = selected.DeviceId;
        try
        {
            ConnectionStatus.SetTransportConnected("Wi-Fi", selected.Address.ToString());
            await manager.ConnectAsync();
            _disconnectButton.IsEnabled = true;
            _connectButton.IsEnabled = false;
            _connectionLamp.Fill = Brushes.LimeGreen;
            _connectionState.Text = $"Wi-Fi канал открыт: {selected.Address}; проверяется контроллер";
            _status.Text = "Отправлен безопасный запрос идентификации по Wi-Fi. Ожидается ответ контроллера.";
        }
        catch (Exception exception)
        {
            await manager.DisposeAsync();
            _connectionManager = null;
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
            DiagnosticObserved?.Invoke("Получен кадр от другого контроллера; кадр проигнорирован.");
            return;
        }

        ProtocolFrameObserved?.Invoke(frame);

        if (frame.Type == "IDENTIFICATION_RESPONSE")
        {
            if (!frame.Payload.TryGetProperty("protocol_version", out var protocolValue)
                || !protocolValue.TryGetInt32(out var protocolVersion)
                || protocolVersion != frame.Version
                || !frame.Payload.TryGetProperty("model", out var modelValue)
                || modelValue.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(modelValue.GetString())
                || !frame.Payload.TryGetProperty("firmware_version", out var firmwareValue)
                || firmwareValue.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(firmwareValue.GetString()))
            {
                _status.Text = "Ответ контроллера не содержит корректную модель, прошивку или версию протокола.";
                return;
            }

            var model = modelValue.GetString()!;
            var firmware = firmwareValue.GetString()!;
            ConnectionStatus.SetDeviceIdentity(frame.DeviceId, model, firmware);
            _identificationCompletion?.TrySetResult(ConnectionStatus.DeviceIdentified);
            _connectionState.Text = $"Контроллер подтверждён: {model}, прошивка {firmware}";
            _status.Text = $"Идентификация подтверждена. Устройство: {frame.DeviceId}; протокол v{frame.Version}.";
        }
        else if (frame.Type == "TIME"
            && ConnectionStatus.DeviceIdentified
            && TryReadRtcTime(frame.Payload, out var rtcTime, out var rtcTimeValid))
        {
            ConnectionStatus.SetDeviceTime(rtcTime, rtcTimeValid);
            _status.Text = rtcTimeValid
                ? "Получено достоверное время непосредственно от RTC DS3231."
                : "Получено показание RTC DS3231; качество времени не подтверждено (OSF или ошибка чтения статуса).";
        }
        else if (frame.Type == "TELEMETRY"
            && ConnectionStatus.DeviceIdentified
            && ConnectionStatus.GatewayCommunicationEnabled != false
            && TryReadMeasurements(frame.Payload, frame.TimestampUtc, out var measurements))
        {
            ConnectionStatus.SetGatewayLinkState(DeviceLinkState.Connected);
            if (TryReadSensorLinkStates(frame.Payload, out var sensorStates))
            {
                foreach (var sensorState in sensorStates)
                    ConnectionStatus.SetSensorLinkState(sensorState.SensorId, sensorState.State);
            }
            else
            {
                foreach (var sensorId in measurements.Select(item => item.SensorId).Distinct())
                    ConnectionStatus.SetSensorLinkState(sensorId, DeviceLinkState.Connected);
            }

            var accepted = 0;
            foreach (var measurement in measurements)
            {
                var sourceKey = MeasurementSourceCatalog.GetSourceKey(measurement.SensorId, measurement.Kind);
                if (sourceKey is null)
                    continue;

                ConnectionStatus.SetMeasurement(sourceKey, measurement.Value, measurement.Unit,
                    measurement.Quality, measurement.Status, measurement.TimestampUtc);
                accepted++;
            }
            if (TryReadSensorCalibrations(frame.Payload, out var calibrations))
            {
                foreach (var calibration in calibrations)
                    ConnectionStatus.SetSensorCalibration(
                        calibration.SensorId, calibration.CurrentFactor, calibration.VoltageFactor);
            }
            _status.Text = $"Получена телеметрия коммутатора: {accepted} измерений.";
        }
        else if (frame.Type == "GATEWAY_RESPONSE")
        {
            if (ConnectionStatus.GatewayCommunicationEnabled != false)
                ConnectionStatus.SetGatewayLinkState(DeviceLinkState.Connected);
            var result = frame.Payload.TryGetProperty("result", out var gatewayResultValue)
                ? gatewayResultValue.GetString()
                : null;
            var message = frame.Payload.TryGetProperty("message", out var gatewayMessageValue)
                ? gatewayMessageValue.GetString()
                : null;
            if (result == "success"
                && frame.Payload.TryGetProperty("sensor_id", out var sensorIdValue)
                && sensorIdValue.TryGetInt32(out var sensorId)
                && sensorId is >= 1 and <= 2)
            {
                ConnectionStatus.SetSensorLinkState(sensorId, DeviceLinkState.Connected);
            }
            _status.Text = result == "success"
                ? message ?? "Получен ответ Gateway."
                : message ?? "Gateway вернул ошибку.";
        }
        else if (frame.Type == "RESPONSE")
        {
            var result = frame.Payload.TryGetProperty("result", out var resultValue)
                ? resultValue.GetString()
                : null;
            var message = frame.Payload.TryGetProperty("message", out var messageValue)
                ? messageValue.GetString()
                : null;
            _status.Text = result == "success"
                ? message ?? "Команда выполнена контроллером."
                : message ?? "Контроллер отклонил команду.";
        }
        else if (frame.Type == "DEVICE_STATUS")
        {
            if (frame.Payload.TryGetProperty("gateway_enabled", out var gatewayEnabledValue)
                && (gatewayEnabledValue.ValueKind == JsonValueKind.True
                    || gatewayEnabledValue.ValueKind == JsonValueKind.False))
            {
                ConnectionStatus.SetGatewayCommunicationEnabled(gatewayEnabledValue.GetBoolean());
            }

            if (frame.Payload.TryGetProperty("gateway_uart_state", out var gatewayStateValue)
                && gatewayStateValue.ValueKind == JsonValueKind.String)
            {
                ConnectionStatus.SetGatewayLinkState(ParseDeviceLinkState(gatewayStateValue.GetString()));
            }

            _status.Text = "Получено состояние коммутатора и шлюза.";
        }
    }

    private sealed record SensorLinkState(int SensorId, DeviceLinkState State);

    private static DeviceLinkState ParseDeviceLinkState(string? state) => state switch
    {
        "connected" => DeviceLinkState.Connected,
        "waiting" => DeviceLinkState.Waiting,
        "disabled" => DeviceLinkState.Disabled,
        "disconnected" or "unavailable" => DeviceLinkState.Disconnected,
        _ => DeviceLinkState.Unknown
    };

    private static bool TryReadSensorLinkStates(
        JsonElement payload, out IReadOnlyList<SensorLinkState> states)
    {
        states = [];
        if (!payload.TryGetProperty("sensor_states", out var items)
            || items.ValueKind != JsonValueKind.Array)
            return false;

        var parsed = new List<SensorLinkState>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object
                || !item.TryGetProperty("sensor_id", out var idValue)
                || !idValue.TryGetInt32(out var sensorId)
                || sensorId is < 1 or > 2
                || !item.TryGetProperty("state", out var stateValue)
                || stateValue.ValueKind != JsonValueKind.String)
                continue;

            parsed.Add(new SensorLinkState(sensorId, ParseDeviceLinkState(stateValue.GetString())));
        }

        states = parsed;
        return parsed.Count > 0;
    }

    private sealed record TelemetryMeasurement(
        int SensorId, string Kind, double Value, string Unit,
        string Quality, string Status, DateTimeOffset TimestampUtc);

    private static bool TryReadMeasurements(
        JsonElement payload, DateTimeOffset frameTimestampUtc,
        out IReadOnlyList<TelemetryMeasurement> measurements)
    {
        measurements = [];
        if (!payload.TryGetProperty("measurements", out var items)
            || items.ValueKind != JsonValueKind.Array)
            return false;

        var parsed = new List<TelemetryMeasurement>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object
                || !item.TryGetProperty("sensor_id", out var sensorIdValue)
                || !sensorIdValue.TryGetInt32(out var sensorId)
                || !item.TryGetProperty("kind", out var kindValue)
                || kindValue.ValueKind != JsonValueKind.String
                || !item.TryGetProperty("value", out var numberValue)
                || numberValue.ValueKind != JsonValueKind.Number
                || !numberValue.TryGetDouble(out var number)
                || !double.IsFinite(number)
                || !item.TryGetProperty("unit", out var unitValue)
                || unitValue.ValueKind != JsonValueKind.String
                || !item.TryGetProperty("quality", out var qualityValue)
                || qualityValue.ValueKind != JsonValueKind.String
                || !item.TryGetProperty("status", out var statusValue)
                || statusValue.ValueKind != JsonValueKind.String)
                return false;

            var kind = kindValue.GetString()!;
            if (MeasurementSourceCatalog.GetSourceKey(sensorId, kind) is null)
                continue;

            // New compact telemetry uses the envelope timestamp for every measurement.
            // Keep accepting legacy frames that still carry timestamp_utc per item.
            var timestampUtc = frameTimestampUtc;
            if (item.TryGetProperty("timestamp_utc", out var timestampValue))
            {
                if (timestampValue.ValueKind != JsonValueKind.String)
                    return false;

                var timestampText = timestampValue.GetString();
                if (string.IsNullOrWhiteSpace(timestampText)
                    || !timestampText.EndsWith("Z", StringComparison.Ordinal)
                    || !DateTimeOffset.TryParse(timestampText, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out timestampUtc))
                    return false;
            }

            parsed.Add(new TelemetryMeasurement(
                sensorId, kind, number, unitValue.GetString()!,
                qualityValue.GetString()!, statusValue.GetString()!, timestampUtc));
        }

        measurements = parsed;
        return true;
    }

    private sealed record SensorCalibration(
        int SensorId, double CurrentFactor, double VoltageFactor);

    private static bool TryReadSensorCalibrations(
        JsonElement payload, out IReadOnlyList<SensorCalibration> calibrations)
    {
        calibrations = [];
        if (!payload.TryGetProperty("sensor_calibrations", out var items)
            || items.ValueKind != JsonValueKind.Array)
            return false;

        var parsed = new List<SensorCalibration>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object
                || !item.TryGetProperty("sensor_id", out var idValue)
                || !idValue.TryGetInt32(out var sensorId)
                || sensorId is < 1 or > 2
                || !item.TryGetProperty("current_factor", out var currentValue)
                || !currentValue.TryGetDouble(out var currentFactor)
                || !double.IsFinite(currentFactor)
                || currentFactor is < 0.001 or > 99.999
                || !item.TryGetProperty("voltage_factor", out var voltageValue)
                || !voltageValue.TryGetDouble(out var voltageFactor)
                || !double.IsFinite(voltageFactor)
                || voltageFactor is < 0.001 or > 99.999)
                return false;

            parsed.Add(new SensorCalibration(sensorId, currentFactor, voltageFactor));
        }

        calibrations = parsed;
        return true;
    }

    private static bool TryReadRtcTime(
        JsonElement payload, out DateTimeOffset rtcTime, out bool qualityValid)
    {
        rtcTime = default;
        qualityValid = false;
        if (!payload.TryGetProperty("source", out var source)
            || source.ValueKind != JsonValueKind.String
            || source.GetString() != "DS3231"
            || !payload.TryGetProperty("quality", out var quality)
            || quality.ValueKind != JsonValueKind.String)
            return false;

        var qualityText = quality.GetString();
        if (qualityText is not ("valid" or "invalid"))
            return false;
        qualityValid = qualityText == "valid";

        if (!payload.TryGetProperty("rtc_reading_utc", out var time))
        {
            if (!qualityValid || !payload.TryGetProperty("rtc_utc", out time))
                return false;
        }
        if (time.ValueKind != JsonValueKind.String)
            return false;

        var text = time.GetString();
        return !string.IsNullOrWhiteSpace(text)
            && text.EndsWith("Z", StringComparison.Ordinal)
            && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out rtcTime);
    }

    private void EnsureConnectionStillSelected()
    {
        if (_connection is null)
            return;

        var selectedName = (_portList.SelectedItem as UsbSerialPortInfo)?.PortName;
        var stillPresent = _ports.Any(port =>
            string.Equals(port.PortName, _connection.PortName, StringComparison.OrdinalIgnoreCase));
        if (!stillPresent || !string.Equals(selectedName, _connection.PortName, StringComparison.OrdinalIgnoreCase))
            _ = DisconnectAsync("Выбранный порт изменился или исчез. Соединение закрыто.");
    }

    private async Task DisconnectAsync(string message, bool failed = false)
    {
        var portName = _activeEndpoint
            ?? (_portList.SelectedItem as UsbSerialPortInfo)?.PortName
            ?? _settings.SelectedPortName;

        _disconnectButton.IsEnabled = false;
        _connectButton.IsEnabled = false;
        _connectionState.Text = "Закрытие соединения...";
        await CloseConnectionAsync();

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

    private async Task CloseConnectionAsync()
    {
        var manager = _connectionManager;
        var connection = _connection;
        _connectionManager = null;
        _connection = null;
        _activeEndpoint = null;
        _expectedDeviceId = null;
        _disconnectButton.IsEnabled = false;
        _connectButton.IsEnabled = true;

        if (manager is not null)
            await manager.DisposeAsync();
        else
            connection?.Dispose();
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
