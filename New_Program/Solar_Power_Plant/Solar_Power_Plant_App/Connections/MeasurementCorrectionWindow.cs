using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SolarPowerPlant;
using SolarPowerPlant.Connections.Core;
using SolarPowerPlant.Connections.Protocol;

namespace SolarPowerPlant.Connections;

public sealed class MeasurementCorrectionWindow : Window
{
    private readonly ConnectionWindow _connection;
    private readonly ComboBox _source;
    private readonly TextBlock _currentValue;
    private readonly TextBox _targetValue;
    private readonly TextBlock _status;
    private readonly Button _applyButton;
    private readonly ComboBox _sensor;
    private readonly TextBlock _voltageCurrent;
    private readonly TextBlock _currentCurrent;
    private readonly TextBox _voltageTarget;
    private readonly TextBox _currentTarget;
    private readonly TextBlock _calibrationStatus;
    private readonly Button _calibrateButton;
    private readonly DispatcherTimer _refreshTimer;
    private TaskCompletionSource<ProtocolFrame>? _pendingResponse;
    private string? _pendingRequestId;
    private TaskCompletionSource<ProtocolFrame>? _pendingCalibrationResponse;
    private string? _pendingCalibrationRequestId;
    private bool _calibrationPending;

    public MeasurementCorrectionWindow(ConnectionWindow connection)
    {
        _connection = connection;
        Title = "Коррекция показаний";
        Width = 560;
        MinWidth = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("SystemWindowBackground");
        Foreground = (Brush)Application.Current.FindResource("SystemWindowText");

        _source = new ComboBox
        {
            MinHeight = 30,
            Margin = new Thickness(0, 5, 0, 12),
            ItemsSource = new[] { "Время DS3231", "Дата DS3231" },
            SelectedIndex = 0
        };
        _source.SelectionChanged += (_, _) => SetTargetFromCurrent();

        _currentValue = new TextBlock
        {
            Text = "--",
            Margin = new Thickness(0, 5, 0, 12),
            FontSize = 16,
            FontWeight = FontWeights.SemiBold
        };
        _targetValue = new TextBox
        {
            MinHeight = 32,
            Padding = new Thickness(7, 5, 7, 5),
            ToolTip = "Для времени: ЧЧ:ММ:СС. Для даты: ДД.ММ.ГГГГ."
        };
        _status = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0),
            Opacity = 0.9
        };
        _applyButton = new Button
        {
            Content = "Применить дату и время",
            MinWidth = 170,
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(0, 12, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        _applyButton.Click += Apply_Click;

        _sensor = new ComboBox
        {
            MinHeight = 30,
            Margin = new Thickness(0, 5, 0, 12),
            ItemsSource = new[] { "Датчик 1", "Датчик 2" },
            SelectedIndex = 0
        };
        _sensor.SelectionChanged += (_, _) =>
        {
            SetCalibrationTargetsFromCurrent();
            RefreshCalibrationValues();
        };
        _voltageCurrent = new TextBlock { Text = "--", VerticalAlignment = VerticalAlignment.Center };
        _currentCurrent = new TextBlock { Text = "--", VerticalAlignment = VerticalAlignment.Center };
        _voltageTarget = new TextBox
        {
            MinHeight = 30,
            Padding = new Thickness(7, 4, 7, 4),
            ToolTip = "Введите точное эталонное напряжение в вольтах"
        };
        _currentTarget = new TextBox
        {
            MinHeight = 30,
            Padding = new Thickness(7, 4, 7, 4),
            ToolTip = "Введите точный эталонный ток в амперах"
        };
        _calibrationStatus = new TextBlock
        {
            Text = "Ожидаю показания и коэффициенты выбранного датчика.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0),
            Opacity = 0.9
        };
        _calibrateButton = new Button
        {
            Content = "Сохранить калибровку датчика",
            MinWidth = 220,
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(0, 12, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            IsEnabled = false
        };
        _calibrateButton.Click += ApplyCalibration_Click;

        var content = new StackPanel { Margin = new Thickness(20) };
        content.Children.Add(new TextBlock
        {
            Text = "Коррекция часов DS3231",
            FontWeight = FontWeights.SemiBold,
            FontSize = 15,
            Margin = new Thickness(0, 0, 0, 8)
        });
        content.Children.Add(new TextBlock { Text = "Выберите, что требуется исправить" });
        content.Children.Add(_source);
        content.Children.Add(new TextBlock { Text = "Текущее значение от DS3231" });
        content.Children.Add(_currentValue);
        content.Children.Add(new TextBlock { Text = "Правильное значение" });
        content.Children.Add(_targetValue);
        content.Children.Add(_status);
        content.Children.Add(_applyButton);

        content.Children.Add(new Separator { Margin = new Thickness(0, 18, 0, 14) });
        content.Children.Add(new TextBlock
        {
            Text = "Калибровка измерительного датчика",
            FontWeight = FontWeights.SemiBold,
            FontSize = 15,
            Margin = new Thickness(0, 0, 0, 8)
        });
        content.Children.Add(new TextBlock { Text = "Выберите датчик" });
        content.Children.Add(_sensor);
        content.Children.Add(CreateCalibrationRow("Напряжение сейчас, В", _voltageCurrent, "Эталонное напряжение, В", _voltageTarget));
        content.Children.Add(CreateCalibrationRow("Ток сейчас, А", _currentCurrent, "Эталонный ток, А", _currentTarget));
        content.Children.Add(_calibrationStatus);
        content.Children.Add(_calibrateButton);
        Content = content;

        _connection.ProtocolFrameObserved += OnProtocolFrame;
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _refreshTimer.Tick += (_, _) =>
        {
            RefreshCurrentValue();
            RefreshCalibrationValues();
        };
        _refreshTimer.Start();

        Loaded += (_, _) =>
        {
            RefreshCurrentValue();
            SetTargetFromCurrent();
            RefreshCalibrationValues();
            SetCalibrationTargetsFromCurrent();
        };
        Closed += (_, _) =>
        {
            _refreshTimer.Stop();
            _connection.ProtocolFrameObserved -= OnProtocolFrame;
            _pendingResponse?.TrySetCanceled();
            _pendingCalibrationResponse?.TrySetCanceled();
        };
    }

    private static UIElement CreateCalibrationRow(
        string currentLabel, TextBlock currentValue, string targetLabel, TextBox targetValue)
    {
        var grid = new Grid { Margin = new Thickness(0, 5, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        left.Children.Add(new TextBlock { Text = currentLabel, Margin = new Thickness(0, 0, 0, 4) });
        left.Children.Add(currentValue);
        var right = new StackPanel();
        right.Children.Add(new TextBlock { Text = targetLabel, Margin = new Thickness(0, 0, 0, 4) });
        right.Children.Add(targetValue);
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    private int SelectedSensorId => _sensor.SelectedIndex + 1;

    private void RefreshCurrentValue()
    {
        if (ConnectionStatus.TryGetDeviceTime(out var current, out var qualityValid))
        {
            _currentValue.Text = _source.SelectedIndex == 1
                ? current.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) + (qualityValid ? "" : " *")
                : current.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + (qualityValid ? "" : " *");
            if (!qualityValid)
                _status.Text = "Время RTC доступно, но его качество не подтверждено. Установка нового значения может исправить флаг OSF.";
        }
        else
        {
            _currentValue.Text = "--";
            _status.Text = "Нет свежего показания DS3231. Подключите контроллер через меню «Проект → Подключения».";
        }
        _applyButton.IsEnabled = ConnectionStatus.DeviceIdentified;
    }

    private void SetTargetFromCurrent()
    {
        if (!ConnectionStatus.TryGetDeviceTime(out var current, out _))
            return;
        _targetValue.Text = _source.SelectedIndex == 1
            ? current.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)
            : current.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    }

    private void RefreshCalibrationValues()
    {
        var sensorId = SelectedSensorId;
        var prefix = "sensor." + sensorId.ToString(CultureInfo.InvariantCulture) + ".";
        var hasVoltage = ConnectionStatus.TryGetMeasurement(prefix + "voltage", out var voltage);
        var hasCurrent = ConnectionStatus.TryGetMeasurement(prefix + "current", out var current);
        _voltageCurrent.Text = hasVoltage ? voltage.ToString("0.######", CultureInfo.CurrentCulture) : "--";
        _currentCurrent.Text = hasCurrent ? current.ToString("0.######", CultureInfo.CurrentCulture) : "--";

        var hasFactors = ConnectionStatus.TryGetSensorCalibration(sensorId, out _, out _);
        _calibrateButton.IsEnabled = !_calibrationPending
            && ConnectionStatus.DeviceIdentified && hasFactors
            && ((hasVoltage && voltage > 0) || (hasCurrent && current > 0));

        if (!ConnectionStatus.DeviceIdentified)
            _calibrationStatus.Text = "Сначала подключите контроллер и дождитесь идентификации.";
        else if (!hasVoltage && !hasCurrent)
            _calibrationStatus.Text = "Ожидаю свежие показания выбранного датчика. Для калибровки достаточно одного измерения — напряжения или тока.";
        else if (!hasFactors)
            _calibrationStatus.Text = "Показания получены. Ожидаю действующие коэффициенты калибровки от датчика.";
        else if (string.IsNullOrWhiteSpace(_calibrationStatus.Text)
            || _calibrationStatus.Text.StartsWith("Ожидаю", StringComparison.Ordinal))
            _calibrationStatus.Text = "Введите эталонные значения. Новые коэффициенты будут рассчитаны с учётом уже действующей калибровки.";
    }

    private void SetCalibrationTargetsFromCurrent()
    {
        var prefix = "sensor." + SelectedSensorId.ToString(CultureInfo.InvariantCulture) + ".";
        if (ConnectionStatus.TryGetMeasurement(prefix + "voltage", out var voltage) && voltage > 0)
            _voltageTarget.Text = voltage.ToString("0.######", CultureInfo.CurrentCulture);
        else
            _voltageTarget.Clear();

        if (ConnectionStatus.TryGetMeasurement(prefix + "current", out var current) && current > 0)
            _currentTarget.Text = current.ToString("0.######", CultureInfo.CurrentCulture);
        else
            _currentTarget.Clear();
    }

    private static bool TryParsePositive(string value, out double parsed)
    {
        return (double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out parsed)
                || double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
            && double.IsFinite(parsed) && parsed > 0;
    }

    private async void ApplyCalibration_Click(object sender, RoutedEventArgs e)
    {
        if (!ConnectionStatus.DeviceIdentified)
        {
            _calibrationStatus.Text = "Сначала подключите контроллер.";
            return;
        }
        var prefix = "sensor." + SelectedSensorId.ToString(CultureInfo.InvariantCulture) + ".";
        var hasVoltage = ConnectionStatus.TryGetMeasurement(prefix + "voltage", out var measuredVoltage);
        var hasCurrent = ConnectionStatus.TryGetMeasurement(prefix + "current", out var measuredCurrent);
        if (!ConnectionStatus.TryGetSensorCalibration(SelectedSensorId, out var oldCurrentFactor, out var oldVoltageFactor))
        {
            _calibrationStatus.Text = "Не получены действующие коэффициенты выбранного датчика.";
            return;
        }

        var calibrateVoltage = !string.IsNullOrWhiteSpace(_voltageTarget.Text);
        var calibrateCurrent = !string.IsNullOrWhiteSpace(_currentTarget.Text);
        if (!calibrateVoltage && !calibrateCurrent)
        {
            _calibrationStatus.Text = "Введите хотя бы одно эталонное значение — напряжение или ток.";
            return;
        }

        var newVoltageFactor = oldVoltageFactor;
        var newCurrentFactor = oldCurrentFactor;
        if (calibrateVoltage)
        {
            if (!hasVoltage || measuredVoltage <= 0
                || !TryParsePositive(_voltageTarget.Text, out var referenceVoltage))
            {
                _calibrationStatus.Text = "Для коррекции напряжения требуется свежее показание и положительное эталонное значение.";
                return;
            }
            newVoltageFactor = oldVoltageFactor * referenceVoltage / measuredVoltage;
        }
        if (calibrateCurrent)
        {
            if (!hasCurrent || measuredCurrent <= 0
                || !TryParsePositive(_currentTarget.Text, out var referenceCurrent))
            {
                _calibrationStatus.Text = "Для коррекции тока требуется свежее показание и положительное эталонное значение.";
                return;
            }
            newCurrentFactor = oldCurrentFactor * referenceCurrent / measuredCurrent;
        }
        if (!double.IsFinite(newVoltageFactor) || !double.IsFinite(newCurrentFactor)
            || newVoltageFactor is < 0.001 or > 99.999
            || newCurrentFactor is < 0.001 or > 99.999)
        {
            _calibrationStatus.Text = "Расчётный коэффициент выходит за допустимый диапазон датчика (0,001–99,999). Проверьте эталонные значения.";
            return;
        }

        try
        {
            _calibrationPending = true;
            _calibrateButton.IsEnabled = false;
            _calibrationStatus.Text = "Отправляю новые коэффициенты через коммутатор и шлюз. Жду подтверждение датчика о записи и проверке EEPROM...";
            var frame = _connection.CreateSensorCalibrationFrame(
                SelectedSensorId, newCurrentFactor, newVoltageFactor);
            _pendingCalibrationRequestId = frame.MessageId;
            _pendingCalibrationResponse = new TaskCompletionSource<ProtocolFrame>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            await _connection.SendProtocolFrameAsync(frame);
            var response = await _pendingCalibrationResponse.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var success = response.Payload.TryGetProperty("result", out var resultValue)
                && resultValue.ValueKind == JsonValueKind.String
                && resultValue.GetString() == "success";
            var message = response.Payload.TryGetProperty("message", out var messageValue)
                ? messageValue.GetString()
                : null;

            if (success)
            {
                if (response.Payload.TryGetProperty("sensor_id", out var idValue)
                    && idValue.TryGetInt32(out var sensorId)
                    && response.Payload.TryGetProperty("current_factor", out var currentFactorValue)
                    && currentFactorValue.TryGetDouble(out var confirmedCurrentFactor)
                    && response.Payload.TryGetProperty("voltage_factor", out var voltageFactorValue)
                    && voltageFactorValue.TryGetDouble(out var confirmedVoltageFactor))
                {
                    ConnectionStatus.SetSensorCalibration(sensorId, confirmedCurrentFactor, confirmedVoltageFactor);
                }
                _calibrationStatus.Text = "Датчик подтвердил запись коэффициентов в EEPROM и проверку повторным чтением. " +
                    (message ?? "Калибровка сохранена.");
            }
            else
            {
                _calibrationStatus.Text = "Датчик не подтвердил сохранение калибровки: " +
                    (message ?? "неизвестная ошибка");
            }
        }
        catch (TimeoutException)
        {
            _calibrationStatus.Text = "За 15 секунд не получено подтверждение датчика. Нельзя считать калибровку сохранённой.";
        }
        catch (Exception exception)
        {
            _calibrationStatus.Text = "Не удалось выполнить калибровку: " + exception.Message;
        }
        finally
        {
            _pendingCalibrationResponse = null;
            _pendingCalibrationRequestId = null;
            _calibrationPending = false;
            RefreshCalibrationValues();
        }
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (!ConnectionStatus.DeviceIdentified)
        {
            SystemDialog.Show(this, "Сначала подключите ESP8266 через меню «Проект → Подключения».",
                Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!ConnectionStatus.TryGetDeviceTime(out var current, out _))
        {
            SystemDialog.Show(this, "Нельзя выполнить коррекцию: актуальное показание DS3231 не получено.",
                Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        DateTime localDateTime;
        if (_source.SelectedIndex == 1)
        {
            if (!DateOnly.TryParseExact(_targetValue.Text.Trim(), "dd.MM.yyyy",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                SystemDialog.Show(this, "Введите дату в формате ДД.ММ.ГГГГ.",
                    Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            localDateTime = date.ToDateTime(TimeOnly.FromDateTime(current.DateTime));
        }
        else
        {
            if (!TimeOnly.TryParseExact(_targetValue.Text.Trim(), "HH:mm:ss",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            {
                SystemDialog.Show(this, "Введите время в формате ЧЧ:ММ:СС.",
                    Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            localDateTime = current.Date.Add(time.ToTimeSpan());
        }

        if (TimeZoneInfo.Local.IsInvalidTime(localDateTime))
        {
            SystemDialog.Show(this, "Это местное время не существует из-за перехода на летнее время. Укажите другое время.",
                Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var utc = new DateTimeOffset(localDateTime,
            TimeZoneInfo.Local.GetUtcOffset(localDateTime)).ToUniversalTime();

        try
        {
            _applyButton.IsEnabled = false;
            _status.Text = "Отправляю команду на ESP8266 и ожидаю подтверждение от DS3231...";
            var frame = _connection.CreateRtcSetFrame(utc);
            _pendingRequestId = frame.MessageId;
            _pendingResponse = new TaskCompletionSource<ProtocolFrame>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            await _connection.SendProtocolFrameAsync(frame);
            var response = await _pendingResponse.Task.WaitAsync(TimeSpan.FromSeconds(6));
            var success = response.Payload.TryGetProperty("result", out var result)
                && result.ValueKind == JsonValueKind.String
                && result.GetString() == "success";
            var message = response.Payload.TryGetProperty("message", out var messageValue)
                ? messageValue.GetString()
                : null;

            _status.Text = success
                ? "ESP8266 подтвердил запись и повторное чтение DS3231. " + (message ?? "Коррекция выполнена.")
                : "Контроллер не выполнил коррекцию: " + (message ?? "неизвестная ошибка");
        }
        catch (TimeoutException)
        {
            _status.Text = "Ответ ESP8266 не получен за 6 секунд. Проверьте соединение и RTC.";
        }
        catch (Exception exception)
        {
            _status.Text = "Не удалось отправить команду: " + exception.Message;
        }
        finally
        {
            _pendingResponse = null;
            _pendingRequestId = null;
            RefreshCurrentValue();
        }
    }

    private void OnProtocolFrame(ProtocolFrame frame)
    {
        if (frame.Type == "RESPONSE" && _pendingResponse is not null && _pendingRequestId is not null
            && TryMatchRequest(frame, _pendingRequestId))
        {
            _pendingResponse.TrySetResult(frame);
            return;
        }

        if (_pendingCalibrationResponse is null || _pendingCalibrationRequestId is null)
            return;

        if (frame.Type == "GATEWAY_RESPONSE" && TryMatchRequest(frame, _pendingCalibrationRequestId))
        {
            _pendingCalibrationResponse.TrySetResult(frame);
            return;
        }

        if (frame.Type == "RESPONSE" && TryMatchRequest(frame, _pendingCalibrationRequestId))
        {
            var result = frame.Payload.TryGetProperty("result", out var resultValue)
                ? resultValue.GetString()
                : null;
            if (result != "success")
                _pendingCalibrationResponse.TrySetResult(frame);
        }
    }

    private static bool TryMatchRequest(ProtocolFrame frame, string requestId)
    {
        return frame.Payload.TryGetProperty("request_id", out var requestIdValue)
            && requestIdValue.ValueKind == JsonValueKind.String
            && string.Equals(requestIdValue.GetString(), requestId, StringComparison.Ordinal);
    }
}
