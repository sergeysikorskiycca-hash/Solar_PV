using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using SolarPowerPlant.Connections.Core;
using SolarPowerPlant.Connections.Protocol;

namespace SolarPowerPlant.Connections;

public sealed class ConnectionDiagnosticsView : UserControl
{
    private readonly ConnectionWindow _connection;
    private readonly Action _openConnectionSettings;
    private readonly ComboBox _deviceFilter;
    private readonly Button _sendPingButton;
    private readonly TextBlock _connectionSummary;
    private readonly TextBox _logTextBox;
    private readonly CheckBox _autoScrollCheckBox;
    private readonly List<LogEntry> _entries = [];
    private readonly DispatcherTimer _refreshTimer;
    private readonly DispatcherTimer _logRefreshTimer;
    private bool _logRefreshPending;
    private const int MaxLogEntries = 100;
    private TaskCompletionSource<ProtocolFrame>? _pendingPingResponse;
    private string? _pendingPingRequestId;

    public ConnectionDiagnosticsView(ConnectionWindow connection, Action openConnectionSettings)
    {
        _connection = connection;
        _openConnectionSettings = openConnectionSettings;

        Background = (System.Windows.Media.Brush)Application.Current.FindResource("SystemWindowBackground");
        Foreground = (System.Windows.Media.Brush)Application.Current.FindResource("SystemWindowText");

        _connectionSummary = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10),
            FontWeight = FontWeights.SemiBold
        };

        var connectionSettingsButton = new Button
        {
            Content = "Настроить подключение…",
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 0, 10)
        };
        connectionSettingsButton.Click += (_, _) => _openConnectionSettings();

        _deviceFilter = new ComboBox
        {
            MinWidth = 190,
            Margin = new Thickness(0, 0, 12, 0),
            ItemsSource = new[]
            {
                "Все сообщения",
                "Коммутатор",
                "Gateway",
                "Датчик 1",
                "Датчик 2"
            },
            SelectedIndex = 0
        };
        _deviceFilter.SelectionChanged += (_, _) => RefreshLog();

        var filterLabel = new TextBlock
        {
            Text = "Показывать:",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0)
        };

        var commandLabel = new TextBlock
        {
            Text = "Команда:",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0)
        };

        var commandList = new ComboBox
        {
            MinWidth = 230,
            Margin = new Thickness(0, 0, 10, 0),
            ItemsSource = new[] { "Проверка связи с Gateway (PING)" },
            SelectedIndex = 0
        };

        _sendPingButton = new Button
        {
            Content = "Отправить",
            Padding = new Thickness(12, 5, 12, 5),
            ToolTip = "Отправить безопасный запрос PING через коммутатор шлюзу Gateway"
        };
        _sendPingButton.Click += SendPing_Click;

        _autoScrollCheckBox = new CheckBox
        {
            Content = "Автопрокрутка",
            IsChecked = true,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14, 0, 12, 0)
        };
        _autoScrollCheckBox.Checked += (_, _) => ScrollLogToEnd();

        var clearLogButton = new Button
        {
            Content = "Очистить журнал",
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 10, 0),
            ToolTip = "Удалить все текущие записи из журнала диагностики"
        };
        clearLogButton.Click += (_, _) =>
        {
            _entries.Clear();
            _logRefreshPending = false;
            _logTextBox.Clear();
        };

        var controls = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 10)
        };
        controls.Children.Add(filterLabel);
        controls.Children.Add(_deviceFilter);
        controls.Children.Add(commandLabel);
        controls.Children.Add(commandList);
        controls.Children.Add(_sendPingButton);
        controls.Children.Add(_autoScrollCheckBox);
        controls.Children.Add(clearLogButton);

        _logTextBox = new TextBox
        {
            IsReadOnly = true,
            IsReadOnlyCaretVisible = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Background = (System.Windows.Media.Brush)Application.Current.FindResource("SystemSurfaceBackground"),
            Foreground = (System.Windows.Media.Brush)Application.Current.FindResource("SystemSurfaceText"),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(7),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            AcceptsTab = true
        };
        var logContextMenu = new ContextMenu();
        var copyLogItem = new MenuItem { Header = "Копировать" };
        copyLogItem.Click += (_, _) =>
        {
            if (_logTextBox.SelectionLength == 0)
                _logTextBox.SelectAll();
            _logTextBox.Copy();
        };
        var selectAllLogItem = new MenuItem { Header = "Выделить всё" };
        selectAllLogItem.Click += (_, _) => _logTextBox.SelectAll();
        logContextMenu.Items.Add(copyLogItem);
        logContextMenu.Items.Add(selectAllLogItem);
        _logTextBox.ContextMenu = logContextMenu;

        var logBorder = new Border
        {
            BorderBrush = (System.Windows.Media.Brush)Application.Current.FindResource("SystemBorderBrush"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(1),
            Child = _logTextBox
        };

        var content = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(_connectionSummary, Dock.Top);
        content.Children.Add(_connectionSummary);
        DockPanel.SetDock(connectionSettingsButton, Dock.Top);
        content.Children.Add(connectionSettingsButton);
        DockPanel.SetDock(controls, Dock.Top);
        content.Children.Add(controls);
        content.Children.Add(logBorder);
        Content = content;

        _connection.ProtocolFrameSent += OnFrameSent;
        _connection.ProtocolFrameObserved += OnFrameReceived;
        _connection.DiagnosticObserved += OnDiagnostic;
        ConnectionStatus.Changed += OnConnectionStatusChanged;

        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _refreshTimer.Tick += (_, _) => RefreshConnectionSummary();

        // Batch log rendering so a burst of incoming frames does not redraw the TextBox per frame.
        _logRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _logRefreshTimer.Tick += (_, _) =>
        {
            if (!_logRefreshPending)
                return;

            _logRefreshPending = false;
            RefreshLog();
        };

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                RefreshConnectionSummary();
                _refreshTimer.Start();
                _logRefreshTimer.Start();
                if (_logRefreshPending)
                    RefreshLog();
            }
            else
            {
                _refreshTimer.Stop();
                _logRefreshTimer.Stop();
            }
        };

        Loaded += (_, _) =>
        {
            RefreshConnectionSummary();
            AddSystemEntry("Журнал диагностики запущен. Здесь отображаются кадры, переданные и полученные через текущее подключение.");
        };

    }

    public void Dispose()
    {
        _pendingPingResponse?.TrySetCanceled();
        _refreshTimer.Stop();
        _logRefreshTimer.Stop();
        _connection.ProtocolFrameSent -= OnFrameSent;
        _connection.ProtocolFrameObserved -= OnFrameReceived;
        _connection.DiagnosticObserved -= OnDiagnostic;
        ConnectionStatus.Changed -= OnConnectionStatusChanged;
    }

    private async void SendPing_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingPingResponse is not null)
            return;

        try
        {
            var frame = _connection.CreateGatewayPingFrame();
            _pendingPingRequestId = frame.MessageId;
            _pendingPingResponse = new TaskCompletionSource<ProtocolFrame>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            _sendPingButton.IsEnabled = false;
            await _connection.SendProtocolFrameAsync(frame);
            AddSystemEntry("Запрос PING отправлен через коммутатор. Ожидаю подтверждение Gateway...");

            var response = await _pendingPingResponse.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var success = response.Payload.TryGetProperty("result", out var resultValue)
                && resultValue.ValueKind == System.Text.Json.JsonValueKind.String
                && resultValue.GetString() == "success";
            var message = response.Payload.TryGetProperty("message", out var messageValue)
                ? messageValue.GetString()
                : null;

            if (response.Type == "RESPONSE")
                AddSystemEntry("Коммутатор отклонил PING: " + (message ?? "причина не указана"));
            else
                AddSystemEntry(success
                    ? "Gateway подтвердил связь. " + (message ?? string.Empty)
                    : "Gateway вернул ошибку: " + (message ?? "причина не указана"));
        }
        catch (TimeoutException)
        {
            AddSystemEntry("Тайм-аут PING: коммутатор принял команду, но за 5 секунд ответ Gateway не поступил.");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            AddSystemEntry("Не удалось отправить PING: " + exception.Message);
        }
        finally
        {
            _pendingPingResponse = null;
            _pendingPingRequestId = null;
            RefreshConnectionSummary();
        }
    }

    private void OnFrameSent(ProtocolFrame frame)
    {
        if (IsVisible)
            AddFrameEntry("↑ ОТПРАВЛЕНО", frame, outgoing: true);
    }

    private void OnFrameReceived(ProtocolFrame frame)
    {
        if (IsVisible)
            AddFrameEntry("↓ ПОЛУЧЕНО", frame, outgoing: false);
        if ((frame.Type is "GATEWAY_RESPONSE" or "RESPONSE")
            && _pendingPingResponse is not null
            && _pendingPingRequestId is not null
            && frame.Payload.TryGetProperty("request_id", out var requestIdValue)
            && requestIdValue.ValueKind == System.Text.Json.JsonValueKind.String
            && string.Equals(requestIdValue.GetString(), _pendingPingRequestId, StringComparison.Ordinal))
        {
            var result = frame.Payload.TryGetProperty("result", out var resultValue)
                ? resultValue.GetString()
                : null;
            if (frame.Type == "GATEWAY_RESPONSE" || result != "success")
                _pendingPingResponse.TrySetResult(frame);
        }
    }

    private void OnDiagnostic(string message)
    {
        if (IsVisible)
            AddSystemEntry(message);
    }

    private void OnConnectionStatusChanged(object? sender, EventArgs e)
    {
        if (!IsVisible)
            return;

        if (Dispatcher.CheckAccess())
            RefreshConnectionSummary();
        else
            Dispatcher.BeginInvoke(new Action(RefreshConnectionSummary));
    }

    private void RefreshConnectionSummary()
    {
        if (ConnectionStatus.State == ConnectionIndicatorState.Connected && ConnectionStatus.DeviceIdentified)
        {
            _connectionSummary.Text =
                $"Подключено: {ConnectionStatus.TransportName} {ConnectionStatus.Endpoint}  |  " +
                $"{ConnectionStatus.DeviceModel}  |  прошивка {ConnectionStatus.FirmwareVersion}";
        }
        else if (ConnectionStatus.State == ConnectionIndicatorState.Connected)
        {
            _connectionSummary.Text =
                $"Канал открыт: {ConnectionStatus.TransportName} {ConnectionStatus.Endpoint}. Ожидается идентификация коммутатора.";
        }
        else if (ConnectionStatus.State == ConnectionIndicatorState.Failed)
        {
            _connectionSummary.Text = $"Ошибка соединения: {ConnectionStatus.Endpoint ?? "неизвестный адрес"}";
        }
        else
        {
            _connectionSummary.Text = "Нет активного соединения. Выберите COM-порт или Wi-Fi контроллер через «Настроить подключение…».";
        }

        var filter = _deviceFilter.SelectedItem as string;
        _sendPingButton.IsEnabled = ConnectionStatus.DeviceIdentified
            && (filter is "Все сообщения" or "Gateway");
    }

    private void AddFrameEntry(string direction, ProtocolFrame frame, bool outgoing)
    {
        if (!IsVisible)
            return;

        var shortId = frame.MessageId.Length > 12 ? frame.MessageId[..12] : frame.MessageId;
        var text = $"{DateTime.Now:HH:mm:ss.fff}  {direction}  {frame.Type}  |  " +
                   $"устройство: {frame.DeviceId}  |  seq: {frame.Sequence}  |  ID: {shortId}{Environment.NewLine}" +
                   frame.Payload.GetRawText();
        AddEntry(new LogEntry(text, frame, outgoing));
    }

    private void AddSystemEntry(string message)
    {
        if (!IsVisible)
            return;

        AddEntry(new LogEntry($"{DateTime.Now:HH:mm:ss.fff}  •  {message}", null, false));
    }

    private void AddEntry(LogEntry entry)
    {
        _entries.Add(entry);
        if (_entries.Count > MaxLogEntries)
            _entries.RemoveAt(0);

        // Keep receiving and retaining frames immediately; update the visible log in batches.
        _logRefreshPending = true;
    }

    private void RefreshLog()
    {
        if (_logTextBox is null)
            return;

        _logRefreshPending = false;

        var previousOffset = 0d;
        var previousSelectionStart = _logTextBox.SelectionStart;
        var previousSelectionLength = _logTextBox.SelectionLength;
        if (_autoScrollCheckBox?.IsChecked != true
            && FindVisualChild<ScrollViewer>(_logTextBox) is { } currentScrollViewer)
        {
            previousOffset = currentScrollViewer.VerticalOffset;
        }

        var filter = _deviceFilter.SelectedItem as string ?? "Все сообщения";
        _logTextBox.Text = string.Join(
            Environment.NewLine + Environment.NewLine,
            _entries.Where(item => MatchesFilter(item, filter)).Select(item => item.Text));

        var selectionStart = Math.Min(previousSelectionStart, _logTextBox.Text.Length);
        var selectionLength = Math.Min(previousSelectionLength, _logTextBox.Text.Length - selectionStart);
        _logTextBox.Select(selectionStart, selectionLength);

        if (_autoScrollCheckBox?.IsChecked == true)
        {
            ScrollLogToEnd();
        }
        else
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (FindVisualChild<ScrollViewer>(_logTextBox) is { } scrollViewer)
                    scrollViewer.ScrollToVerticalOffset(previousOffset);
            }));
        }
    }

    private void ScrollLogToEnd()
    {
        _logTextBox.CaretIndex = _logTextBox.Text.Length;
        _logTextBox.ScrollToEnd();
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var childCount = VisualTreeHelper.GetChildrenCount(parent);
        for (var index = 0; index < childCount; index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T result)
                return result;

            if (FindVisualChild<T>(child) is { } descendant)
                return descendant;
        }

        return null;
    }

    private static bool MatchesFilter(LogEntry entry, string filter)
    {
        if (entry.Frame is null || filter == "Все сообщения")
            return true;

        var frame = entry.Frame;
        var command = frame.Payload.TryGetProperty("command", out var commandValue)
            && commandValue.ValueKind == System.Text.Json.JsonValueKind.String
                ? commandValue.GetString()
                : null;

        return filter switch
        {
            "Коммутатор" =>
                frame.Type is "IDENTIFICATION_RESPONSE" or "TIME" or "DEVICE_STATUS" or "RESPONSE"
                || (frame.Type == "COMMAND" && command == "RTC_SET"),
            "Gateway" =>
                frame.Type is "GATEWAY_RESPONSE" or "RESPONSE" or "TELEMETRY"
                || (frame.Type == "COMMAND" && (command is "PING" or "SENSOR_OTA" or "SENSOR_CALIBRATION")),
            "Датчик 1" => MatchesSensor(frame, 1),
            "Датчик 2" => MatchesSensor(frame, 2),
            _ => true
        };
    }

    private static bool MatchesSensor(ProtocolFrame frame, int sensorId)
    {
        if (frame.Payload.TryGetProperty("sensor_id", out var idValue)
            && idValue.TryGetInt32(out var id) && id == sensorId)
            return true;

        if (frame.Type == "TELEMETRY"
            && frame.Payload.TryGetProperty("measurements", out var measurements)
            && measurements.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            foreach (var measurement in measurements.EnumerateArray())
            {
                if (measurement.ValueKind == System.Text.Json.JsonValueKind.Object
                    && measurement.TryGetProperty("sensor_id", out var measurementId)
                    && measurementId.TryGetInt32(out var measurementSensorId)
                    && measurementSensorId == sensorId)
                    return true;
            }
        }

        return false;
    }

    private sealed record LogEntry(string Text, ProtocolFrame? Frame, bool Outgoing);
}
