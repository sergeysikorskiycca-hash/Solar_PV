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
    private readonly DispatcherTimer _refreshTimer;
    private TaskCompletionSource<ProtocolFrame>? _pendingResponse;
    private string? _pendingRequestId;

    public MeasurementCorrectionWindow(ConnectionWindow connection)
    {
        _connection = connection;
        Title = "Коррекция показаний";
        Width = 480;
        MinWidth = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("SystemWindowBackground");
        Foreground = (Brush)Application.Current.FindResource("SystemWindowText");

        _source = new ComboBox
        {
            MinHeight = 30,
            Margin = new Thickness(0, 5, 0, 14),
            ItemsSource = new[] { "Время DS3231", "Дата DS3231" },
            SelectedIndex = 0
        };
        _source.SelectionChanged += (_, _) => SetTargetFromCurrent();

        _currentValue = new TextBlock
        {
            Text = "--",
            Margin = new Thickness(0, 5, 0, 14),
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
            Margin = new Thickness(0, 12, 0, 0),
            Opacity = 0.9
        };
        _applyButton = new Button
        {
            Content = "Применить",
            MinWidth = 110,
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(0, 16, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        _applyButton.Click += Apply_Click;

        var content = new StackPanel { Margin = new Thickness(20) };
        content.Children.Add(new TextBlock
        {
            Text = "Выберите показание ESP8266",
            FontWeight = FontWeights.SemiBold
        });
        content.Children.Add(_source);
        content.Children.Add(new TextBlock { Text = "Текущее значение от DS3231" });
        content.Children.Add(_currentValue);
        content.Children.Add(new TextBlock { Text = "Правильное значение" });
        content.Children.Add(_targetValue);
        content.Children.Add(_status);
        content.Children.Add(_applyButton);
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
        };
    }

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
        if (frame.Type != "RESPONSE" || _pendingResponse is null || _pendingRequestId is null)
            return;
        if (!frame.Payload.TryGetProperty("request_id", out var requestId)
            || requestId.ValueKind != JsonValueKind.String
            || !string.Equals(requestId.GetString(), _pendingRequestId, StringComparison.Ordinal))
            return;
        _pendingResponse.TrySetResult(frame);
    }
}
