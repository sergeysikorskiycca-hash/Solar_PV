using System.Globalization;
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
    private const int TimeIndex = 0;
    private const int DateIndex = 1;
    private const int String1VoltageIndex = 2;
    private const int String1CurrentIndex = 3;
    private const int String2VoltageIndex = 4;
    private const int String2CurrentIndex = 5;

    private readonly ConnectionWindow _connection;
    private readonly ComboBox _source;
    private readonly TextBlock _currentLabel;
    private readonly TextBlock _currentValue;
    private readonly TextBlock _targetLabel;
    private readonly TextBox _targetValue;
    private readonly TextBlock _status;
    private readonly Button _applyButton;
    private readonly DispatcherTimer _refreshTimer;
    private TaskCompletionSource<ProtocolFrame>? _pendingResponse;
    private string? _pendingRequestId;
    private TaskCompletionSource<ProtocolFrame>? _pendingCalibrationResponse;
    private string? _pendingCalibrationRequestId;
    private ProtocolFrame? _retryCalibrationFrame;
    private int _retryCalibrationSensorId;
    private readonly Button _retryCalibrationButton;
    private bool _operationPending;

    public MeasurementCorrectionWindow(ConnectionWindow connection)
    {
        _connection = connection;
        Title = "Коррекция показаний";
        Width = 480;
        MinWidth = 440;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("SystemWindowBackground");
        Foreground = (Brush)Application.Current.FindResource("SystemWindowText");

        _source = new ComboBox
        {
            MinHeight = 30,
            Margin = new Thickness(0, 5, 0, 14),
            ItemsSource = new[]
            {
                "Время",
                "Дата",
                "Стринг 1 — напряжение",
                "Стринг 1 — ток",
                "Стринг 2 — напряжение",
                "Стринг 2 — ток"
            },
            SelectedIndex = TimeIndex
        };
        _source.SelectionChanged += (_, _) => SelectionChanged();

        _currentLabel = new TextBlock { Text = "Текущее значение" };
        _currentValue = new TextBlock
        {
            Text = "--",
            Margin = new Thickness(0, 5, 0, 14),
            FontSize = 16,
            FontWeight = FontWeights.SemiBold
        };
        _targetLabel = new TextBlock { Text = "Правильное значение" };
        _targetValue = new TextBox
        {
            MinHeight = 32,
            Padding = new Thickness(7, 5, 7, 5)
        };
        _status = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0),
            Opacity = 0.9
        };
        _applyButton = new Button
        {
            Content = "Применить коррекцию",
            MinWidth = 180,
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(0, 12, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        _applyButton.Click += Apply_Click;
        _retryCalibrationButton = new Button
        {
            Content = "Отправить команду повторно",
            MinWidth = 210,
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(0, 8, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            Visibility = Visibility.Collapsed,
            IsEnabled = false
        };
        _retryCalibrationButton.Click += RetryCalibration_Click;

        var content = new StackPanel { Margin = new Thickness(20) };
        content.Children.Add(new TextBlock
        {
            Text = "Что требуется скорректировать",
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 5)
        });
        content.Children.Add(_source);
        content.Children.Add(_currentLabel);
        content.Children.Add(_currentValue);
        content.Children.Add(_targetLabel);
        content.Children.Add(_targetValue);
        content.Children.Add(_status);
        content.Children.Add(_applyButton);
        content.Children.Add(_retryCalibrationButton);
        Content = content;

        _connection.ProtocolFrameObserved += OnProtocolFrame;
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _refreshTimer.Tick += (_, _) => RefreshCurrentValue();
        _refreshTimer.Start();

        Loaded += (_, _) =>
        {
            RefreshCurrentValue();
            SetTargetFromCurrent();
        };
        Closed += (_, _) =>
        {
            _refreshTimer.Stop();
            _connection.ProtocolFrameObserved -= OnProtocolFrame;
            _pendingResponse?.TrySetCanceled();
            _pendingCalibrationResponse?.TrySetCanceled();
        };
    }

    private int SelectedIndex => _source.SelectedIndex;

    private bool IsClockSelection => SelectedIndex is TimeIndex or DateIndex;

    private bool IsVoltageSelection => SelectedIndex is String1VoltageIndex or String2VoltageIndex;

    private int SelectedSensorId => SelectedIndex is String1VoltageIndex or String1CurrentIndex ? 1 : 2;

    private string SelectedMeasurementKind => IsVoltageSelection ? "voltage" : "current";

    private string SelectedMeasurementUnit => IsVoltageSelection ? "В" : "А";

    private string SelectedMeasurementSourceKey =>
        $"sensor.{SelectedSensorId.ToString(CultureInfo.InvariantCulture)}.{SelectedMeasurementKind}";

    private void SelectionChanged()
    {
        _status.Text = string.Empty;
        UpdateLabels();
        RefreshCurrentValue();
        SetTargetFromCurrent();
    }

    private void UpdateLabels()
    {
        if (SelectedIndex == TimeIndex)
        {
            _currentLabel.Text = "Текущее время DS3231";
            _targetLabel.Text = "Правильное время (ЧЧ:ММ:СС)";
            _targetValue.ToolTip = "Введите время в формате ЧЧ:ММ:СС.";
        }
        else if (SelectedIndex == DateIndex)
        {
            _currentLabel.Text = "Текущая дата DS3231";
            _targetLabel.Text = "Правильная дата (ДД.ММ.ГГГГ)";
            _targetValue.ToolTip = "Введите дату в формате ДД.ММ.ГГГГ.";
        }
        else
        {
            _currentLabel.Text = "Текущее показание (" + SelectedMeasurementUnit + ")";
            _targetLabel.Text = "Эталонное значение (" + SelectedMeasurementUnit + ")";
            _targetValue.ToolTip = "Введите точное эталонное значение в " + SelectedMeasurementUnit + ".";
        }
    }

    private void RefreshCurrentValue()
    {
        UpdateRetryCalibrationButton();
        if (IsClockSelection)
        {
            if (ConnectionStatus.TryGetDeviceTime(out var current, out var qualityValid))
            {
                _currentValue.Text = SelectedIndex == DateIndex
                    ? current.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) + (qualityValid ? "" : " *")
                    : current.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + (qualityValid ? "" : " *");

                if (!qualityValid)
                    _status.Text = "Время RTC доступно, но его качество не подтверждено. Коррекция может исправить флаг OSF.";
                else if (_status.Text.StartsWith("Нет свежего", StringComparison.Ordinal))
                    _status.Text = string.Empty;
                _applyButton.IsEnabled = !_operationPending && ConnectionStatus.DeviceIdentified;
            }
            else
            {
                _currentValue.Text = "--";
                _status.Text = "Нет свежего показания DS3231. Подключите контроллер через меню «Проект → Подключения».";
                _applyButton.IsEnabled = false;
            }
            return;
        }

        if (ConnectionStatus.TryGetMeasurement(SelectedMeasurementSourceKey, out var measurement))
        {
            _currentValue.Text = measurement.ToString("0.######", CultureInfo.CurrentCulture) + " " + SelectedMeasurementUnit;
            if (_status.Text.StartsWith("Нет свежего", StringComparison.Ordinal)
                || _status.Text.StartsWith("Ожидаю", StringComparison.Ordinal))
                _status.Text = string.Empty;

            var hasFactors = ConnectionStatus.TryGetSensorCalibration(
                SelectedSensorId, out _, out _);
            _applyButton.IsEnabled = !_operationPending
                && ConnectionStatus.DeviceIdentified && hasFactors;
            if (!hasFactors)
                _status.Text = "Получены показания, но ещё не получены коэффициенты калибровки датчика. Ожидаю телеметрию с коэффициентами из EEPROM.";
        }
        else
        {
            _currentValue.Text = "--";
            if (ConnectionStatus.TryGetMeasurementStatus(SelectedMeasurementSourceKey,
                    out var quality, out var measurementStatus) && quality != "valid")
            {
                _status.Text = measurementStatus switch
                {
                    "i2c_read_error" => "Ошибка чтения INA226 по I²C. Показание скрыто и коррекция заблокирована до восстановления датчика.",
                    "sensor_status_unavailable" => "Датчик не передаёт признаки достоверности измерений. Обновите прошивку Sensor.",
                    _ => "Качество измерения не подтверждено (" + measurementStatus + "). Коррекция заблокирована."
                };
            }
            else
            {
                _status.Text = "Ожидаю свежие достоверные показания выбранного измерения от контроллера.";
            }
            _applyButton.IsEnabled = false;
        }
    }

    private void SetTargetFromCurrent()
    {
        if (IsClockSelection)
        {
            if (!ConnectionStatus.TryGetDeviceTime(out var current, out _))
            {
                _targetValue.Clear();
                return;
            }

            _targetValue.Text = SelectedIndex == DateIndex
                ? current.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)
                : current.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            return;
        }

        if (ConnectionStatus.TryGetMeasurement(SelectedMeasurementSourceKey, out var measurement))
            _targetValue.Text = measurement.ToString("0.######", CultureInfo.CurrentCulture);
        else
            _targetValue.Clear();
    }

    private static bool TryParseFiniteNonZero(string value, out double parsed)
    {
        return (double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out parsed)
                || double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
            && double.IsFinite(parsed) && parsed != 0;
    }

    private static bool TryParsePositive(string value, out double parsed)
    {
        return TryParseFiniteNonZero(value, out parsed) && parsed > 0;
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (!ConnectionStatus.DeviceIdentified)
        {
            _status.Text = "Сначала подключите ESP8266 через меню «Проект → Подключения».";
            return;
        }

        if (IsClockSelection)
            await ApplyClockCorrectionAsync();
        else
            await ApplyMeasurementCorrectionAsync();
    }

    private async Task ApplyClockCorrectionAsync()
    {
        if (!ConnectionStatus.TryGetDeviceTime(out var current, out _))
        {
            _status.Text = "Нельзя выполнить коррекцию: актуальное показание DS3231 не получено.";
            return;
        }

        DateTime localDateTime;
        if (SelectedIndex == DateIndex)
        {
            if (!DateOnly.TryParseExact(_targetValue.Text.Trim(), "dd.MM.yyyy",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                _status.Text = "Введите дату в формате ДД.ММ.ГГГГ.";
                return;
            }
            localDateTime = date.ToDateTime(TimeOnly.FromDateTime(current.DateTime));
        }
        else
        {
            if (!TimeOnly.TryParseExact(_targetValue.Text.Trim(), "HH:mm:ss",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            {
                _status.Text = "Введите время в формате ЧЧ:ММ:СС.";
                return;
            }
            localDateTime = current.Date.Add(time.ToTimeSpan());
        }

        if (TimeZoneInfo.Local.IsInvalidTime(localDateTime))
        {
            _status.Text = "Это местное время не существует из-за перехода на летнее время. Укажите другое время.";
            return;
        }

        var utc = new DateTimeOffset(localDateTime,
            TimeZoneInfo.Local.GetUtcOffset(localDateTime)).ToUniversalTime();

        try
        {
            _operationPending = true;
            _applyButton.IsEnabled = false;
            _status.Text = "Отправляю команду на ESP8266 и ожидаю подтверждение от DS3231...";
            var frame = _connection.CreateRtcSetFrame(utc);
            _pendingRequestId = frame.MessageId;
            _pendingResponse = new TaskCompletionSource<ProtocolFrame>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            await _connection.SendProtocolFrameAsync(frame);
            var response = await _pendingResponse.Task.WaitAsync(TimeSpan.FromSeconds(6));
            var success = response.Payload.TryGetProperty("result", out var result)
                && result.ValueKind == System.Text.Json.JsonValueKind.String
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
            _connection.ReportDiagnostic("Тайм-аут RTC_SET: за 6 секунд не получено подтверждение записи и повторного чтения DS3231.");
        }
        catch (Exception exception)
        {
            _status.Text = "Не удалось отправить команду: " + exception.Message;
            _connection.ReportDiagnostic("Ошибка RTC_SET: " + exception.Message);
        }
        finally
        {
            _pendingResponse = null;
            _pendingRequestId = null;
            _operationPending = false;
            RefreshCurrentValue();
        }
    }

    private async Task ApplyMeasurementCorrectionAsync()
    {
        if (_retryCalibrationFrame is not null)
        {
            _status.Text = "Сначала завершите предыдущую операцию: для неё доступна повторная отправка с тем же request_id.";
            return;
        }

        if (!ConnectionStatus.TryGetMeasurement(SelectedMeasurementSourceKey, out var measuredValue)
            || !double.IsFinite(measuredValue) || measuredValue == 0)
        {
            _status.Text = "Нет свежего ненулевого показания выбранного датчика. Для расчёта коэффициента измеренное значение не должно быть равно нулю.";
            return;
        }

        var validReference = IsVoltageSelection
            ? TryParsePositive(_targetValue.Text, out var referenceValue)
            : TryParseFiniteNonZero(_targetValue.Text, out referenceValue);
        if (!validReference)
        {
            _status.Text = IsVoltageSelection
                ? "Введите положительное эталонное напряжение."
                : "Введите ненулевое эталонное значение тока. Для отрицательного направления укажите отрицательное значение.";
            return;
        }

        if (Math.Sign(referenceValue) != Math.Sign(measuredValue))
        {
            _status.Text = "Знак эталонного тока должен совпадать со знаком текущего показания. Это сохраняет направление тока и положительный коэффициент калибровки.";
            return;
        }

        if (!ConnectionStatus.TryGetSensorCalibration(
                SelectedSensorId, out var oldCurrentFactor, out var oldVoltageFactor))
        {
            _status.Text = "Не получены действующие коэффициенты выбранного датчика.";
            return;
        }

        var newCurrentFactor = oldCurrentFactor;
        var newVoltageFactor = oldVoltageFactor;
        if (IsVoltageSelection)
            newVoltageFactor = oldVoltageFactor * referenceValue / measuredValue;
        else
            newCurrentFactor = oldCurrentFactor * referenceValue / measuredValue;

        if (!double.IsFinite(newVoltageFactor) || !double.IsFinite(newCurrentFactor)
            || newVoltageFactor is < 0.001 or > 99.999
            || newCurrentFactor is < 0.001 or > 99.999)
        {
            _status.Text = "Расчётный коэффициент выходит за допустимый диапазон датчика (0,001–99,999). Проверьте эталонное значение.";
            return;
        }

        try
        {
            _retryCalibrationSensorId = SelectedSensorId;
            _retryCalibrationFrame = _connection.CreateSensorCalibrationFrame(
                _retryCalibrationSensorId, newCurrentFactor, newVoltageFactor);
            await SendCalibrationFrameAsync(isRetry: false);
        }
        catch (Exception exception)
        {
            _status.Text = "Не удалось подготовить команду коррекции: " + exception.Message;
            _connection.ReportDiagnostic("Ошибка подготовки SENSOR_CALIBRATION: " + exception.Message);
            _retryCalibrationFrame = null;
            UpdateRetryCalibrationButton();
        }
    }

    private async void RetryCalibration_Click(object sender, RoutedEventArgs e)
    {
        if (_retryCalibrationFrame is null || _operationPending)
            return;

        if (!ConnectionStatus.DeviceIdentified)
        {
            _status.Text = "Для повторной отправки сначала восстановите соединение с коммутатором.";
            return;
        }

        await SendCalibrationFrameAsync(isRetry: true);
    }

    private async Task SendCalibrationFrameAsync(bool isRetry)
    {
        if (_retryCalibrationFrame is null)
            return;

        try
        {
            _operationPending = true;
            _applyButton.IsEnabled = false;
            _retryCalibrationButton.IsEnabled = false;
            _retryCalibrationButton.Visibility = Visibility.Collapsed;
            _status.Text = isRetry
                ? "Повторно отправляю ту же команду с прежним request_id. Датчик проверит, не была ли эта коррекция уже сохранена..."
                : "Отправляю коррекцию через коммутатор и шлюз. Жду подтверждение датчика о записи и проверке EEPROM...";

            _pendingCalibrationRequestId = _retryCalibrationFrame.MessageId;
            _pendingCalibrationResponse = new TaskCompletionSource<ProtocolFrame>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            await _connection.SendProtocolFrameAsync(_retryCalibrationFrame);
            var response = await _pendingCalibrationResponse.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var success = response.Payload.TryGetProperty("result", out var resultValue)
                && resultValue.ValueKind == System.Text.Json.JsonValueKind.String
                && resultValue.GetString() == "success";
            var message = response.Payload.TryGetProperty("message", out var messageValue)
                && messageValue.ValueKind == System.Text.Json.JsonValueKind.String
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

                _status.Text = "Датчик подтвердил запись коэффициентов в EEPROM и проверку повторным чтением. "
                    + (message ?? "Коррекция сохранена.");
                _retryCalibrationFrame = null;
                _retryCalibrationButton.Visibility = Visibility.Collapsed;
                _connection.ReportDiagnostic(
                    $"SENSOR_CALIBRATION успешно завершена для датчика {_retryCalibrationSensorId}; request_id={_pendingCalibrationRequestId}.");
            }
            else
            {
                var errorCode = response.Payload.TryGetProperty("error_code", out var errorValue)
                    && errorValue.ValueKind == System.Text.Json.JsonValueKind.String
                    ? errorValue.GetString()
                    : null;
                _status.Text = "Датчик не подтвердил сохранение коррекции: "
                    + (message ?? errorCode ?? "неизвестная ошибка")
                    + " Можно отправить ту же команду повторно.";
                _retryCalibrationButton.Content =
                    $"Отправить команду повторно (датчик {_retryCalibrationSensorId})";
                _retryCalibrationButton.Visibility = Visibility.Visible;
                _connection.ReportDiagnostic(
                    $"SENSOR_CALIBRATION не подтверждена для датчика {_retryCalibrationSensorId}; request_id={_pendingCalibrationRequestId}; error={errorCode ?? "unknown"}.");
            }
        }
        catch (TimeoutException)
        {
            _status.Text = "За 15 секунд не получено подтверждение датчика. Нельзя считать коррекцию сохранённой. "
                + "Можно отправить ту же команду повторно.";
            _retryCalibrationButton.Content =
                $"Отправить команду повторно (датчик {_retryCalibrationSensorId})";
            _retryCalibrationButton.Visibility = Visibility.Visible;
            _connection.ReportDiagnostic(
                $"Тайм-аут SENSOR_CALIBRATION: датчик {_retryCalibrationSensorId}, запрос {_pendingCalibrationRequestId}. "
                + "Сквозное подтверждение EEPROM не получено; доступна ручная повторная отправка с тем же request_id.");
        }
        catch (Exception exception)
        {
            _status.Text = "Не удалось выполнить коррекцию: " + exception.Message
                + " Можно отправить ту же команду повторно.";
            _retryCalibrationButton.Content =
                $"Отправить команду повторно (датчик {_retryCalibrationSensorId})";
            _retryCalibrationButton.Visibility = Visibility.Visible;
            _connection.ReportDiagnostic(
                $"Ошибка SENSOR_CALIBRATION: датчик {_retryCalibrationSensorId}, request_id={_pendingCalibrationRequestId}: {exception.Message}");
        }
        finally
        {
            _pendingCalibrationResponse = null;
            _pendingCalibrationRequestId = null;
            _operationPending = false;
            UpdateRetryCalibrationButton();
            RefreshCurrentValue();
        }
    }

    private void UpdateRetryCalibrationButton()
    {
        _retryCalibrationButton.IsEnabled = !_operationPending
            && _retryCalibrationFrame is not null
            && ConnectionStatus.DeviceIdentified;
        if (_retryCalibrationFrame is null)
            _retryCalibrationButton.Visibility = Visibility.Collapsed;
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
            {
                _pendingCalibrationResponse.TrySetResult(frame);
                return;
            }

            // This is only the Switchboard intermediate acceptance/forwarding confirmation.
            // It must never complete the calibration operation.
            _status.Text = "Промежуточное подтверждение: кадр отправлен UART-передатчиком коммутатора. Удалённое получение ещё не подтверждено. "
                + "Ожидаю окончательное подтверждение датчика после записи и проверки EEPROM...";
            _connection.ReportDiagnostic(
                $"SENSOR_CALIBRATION request_id={_pendingCalibrationRequestId}: UART-передатчик Switchboard принял кадр; удалённое получение не подтверждено, ожидание EEPROM-подтверждения датчика продолжается.");
        }
    }

    private static bool TryMatchRequest(ProtocolFrame frame, string requestId)
    {
        return frame.Payload.TryGetProperty("request_id", out var requestIdValue)
            && requestIdValue.ValueKind == System.Text.Json.JsonValueKind.String
            && string.Equals(requestIdValue.GetString(), requestId, StringComparison.Ordinal);
    }
}
