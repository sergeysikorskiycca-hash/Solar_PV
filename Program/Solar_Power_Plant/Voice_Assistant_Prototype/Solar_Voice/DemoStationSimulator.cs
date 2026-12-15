using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SolarVoice;

public partial class MainWindow
{
    private readonly DemoStationSimulator _demoStation = new();
    private object? _demoSpeechVoice;

    private void InitializeDemoMode()
    {
        DemoCommandTextBox.Text = "Сколько сейчас вырабатывает первая строка?";
        if (DemoIntentComboBox.Items.Count > 0) DemoIntentComboBox.SelectedIndex = 0;
        UpdateDemoTelemetryDisplay();
        DemoResponseTextBlock.Text = "Демонстрационная станция готова. Можно вводить команды или произнести их в микрофон.";
    }

    private void RunDemoCommand_Click(object sender, RoutedEventArgs e) => ProcessDemoCommand(DemoCommandTextBox.Text);

    private void DemoCommandTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ProcessDemoCommand(DemoCommandTextBox.Text);
            e.Handled = true;
        }
    }

    private void LearnDemoPhrase_Click(object sender, RoutedEventArgs e)
    {
        var phrase = DemoCommandTextBox.Text;
        var intent = (DemoIntentComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        if (!_demoStation.Learn(phrase, intent, out var message))
        {
            StatusTextBlock.Text = message;
            return;
        }

        DemoResponseTextBlock.Text = message;
        StatusTextBlock.Text = "Новая фраза сохранена локально. Реальная станция и оборудование не затрагивались.";
    }

    private void ProcessDemoCommand(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return;
        DemoCommandTextBox.Text = command;
        var result = _demoStation.Execute(command);
        DemoResponseTextBlock.Text = result.Response;
        UpdateDemoTelemetryDisplay();
        StatusTextBlock.Text = result.Recognized
            ? "Демо-команда обработана локально. Реальная станция и оборудование не затрагивались."
            : "Не удалось определить намерение. Можно переформулировать запрос или обучить Solar Voice этой фразе.";
        if (result.Recognized) SpeakDemoResponse(result.Response);
    }

    private void ShowDemoCommands_Click(object sender, RoutedEventArgs e)
    {
        DemoResponseTextBlock.Text =
            "Попробуйте разные формулировки:\\n" +
            "• Что там по первой панели?\\n" +
            "• Сколько ватт даёт вторая?\\n" +
            "• А вместе сколько?\\n" +
            "• А ток? / А напряжение?\\n" +
            "• Что с температурой?\\n" +
            "• Есть какие-нибудь проблемы?\\n" +
            "• Расскажи подробнее. / Повтори.\\n" +
            "• Включи / отключи тестовую нагрузку.\\n" +
            "• Создай / сбрось предупреждение.\\n\\n" +
            "Новую фразу можно обучить: введите её, выберите смысл и нажмите «Запомнить фразу».";
    }

    private void UpdateDemoTelemetryDisplay()
    {
        DemoTelemetryTextBlock.Text =
            "ДЕМО-РЕЖИМ · ВИРТУАЛЬНЫЕ ДАННЫЕ · НЕ ПОДКЛЮЧЕНО К ОБОРУДОВАНИЮ\n" +
            $"Строка 1: {_demoStation.FirstVoltage:0.0} В  |  {_demoStation.FirstCurrent:0.00} А  |  {_demoStation.FirstPower:0} Вт\n" +
            $"Строка 2: {_demoStation.SecondVoltage:0.0} В  |  {_demoStation.SecondCurrent:0.00} А  |  {_demoStation.SecondPower:0} Вт\n" +
            $"Итого: {_demoStation.TotalPower:0} Вт  |  Контроллер: {_demoStation.ControllerTemperature:0.0} °C\n" +
            $"Связь: коммутатор — {_demoStation.SwitchboardConnectedText}; шлюз — {_demoStation.GatewayConnectedText}; датчики — {_demoStation.SensorsConnectedText}\n" +
            $"Тестовая нагрузка: {(_demoStation.DemoLoadEnabled ? "ВКЛЮЧЕНА" : "выключена")}  |  Предупреждение: {(_demoStation.WarningActive ? "активно" : "нет")}";
    }

    private void SpeakDemoResponse(string response)
    {
        try
        {
            if (_demoSpeechVoice is null)
            {
                var voiceType = Type.GetTypeFromProgID("SAPI.SpVoice", throwOnError: false);
                if (voiceType is null)
                    throw new InvalidOperationException("В Windows не найден локальный компонент SAPI.SpVoice.");
                _demoSpeechVoice = Activator.CreateInstance(voiceType)
                    ?? throw new InvalidOperationException("Не удалось создать локальный синтезатор речи Windows.");
            }

            _demoSpeechVoice.GetType().InvokeMember(
                "Speak",
                BindingFlags.InvokeMethod | BindingFlags.Public | BindingFlags.Instance,
                binder: null,
                target: _demoSpeechVoice,
                args: new object[] { response, 1 });
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text += $" Озвучивание недоступно: {ex.GetBaseException().Message}";
        }
    }

    private void DisposeDemoSpeech()
    {
        if (_demoSpeechVoice is not null && Marshal.IsComObject(_demoSpeechVoice))
        {
            try { Marshal.FinalReleaseComObject(_demoSpeechVoice); } catch { }
        }
        _demoSpeechVoice = null;
    }
}

internal enum DemoIntent
{
    PowerFirst, PowerSecond, PowerTotal, Voltage, Current, Temperature,
    Status, LoadOn, LoadOff, WarningReset, WarningCreate, Time, Summary,
    Help, Repeat, Details, Greeting, Thanks
}

internal sealed class DemoStationSimulator
{
    private readonly DemoCommandInterpreter _interpreter = new();
    private string _lastResponse = "Пока нет предыдущего ответа.";
    private DemoIntent? _lastIntent;

    public double FirstVoltage => 32.4;
    public double FirstCurrent => 5.56;
    public double FirstPower => FirstVoltage * FirstCurrent;
    public double SecondVoltage => 31.8;
    public double SecondCurrent => 4.56;
    public double SecondPower => SecondVoltage * SecondCurrent;
    public double TotalPower => FirstPower + SecondPower;
    public double ControllerTemperature => 34.5;
    public bool SwitchboardConnected => true;
    public bool GatewayConnected => true;
    public bool SensorsConnected => true;
    public bool DemoLoadEnabled { get; private set; }
    public bool WarningActive { get; private set; } = true;

    public string SwitchboardConnectedText => SwitchboardConnected ? "подключён" : "нет связи";
    public string GatewayConnectedText => GatewayConnected ? "подключён" : "нет связи";
    public string SensorsConnectedText => SensorsConnected ? "на связи" : "нет связи";

    public bool Learn(string phrase, string? intentName, out string message)
    {
        if (!Enum.TryParse<DemoIntent>(intentName, ignoreCase: true, out var intent))
        {
            message = "Выберите, какое действие должна означать новая фраза.";
            return false;
        }
        if (!_interpreter.Learn(phrase, intent, out message)) return false;
        message = $"Запомнил фразу «{phrase.Trim()}». Теперь она будет означать: {GetIntentDescription(intent)}.";
        return true;
    }

    public DemoCommandResult Execute(string input)
    {
        if (!_interpreter.TryResolve(input, _lastIntent, out var intent, out var clarification))
            return new(false, "Пока не понял запрос. Попробуйте иначе или обучите меня этой фразе.");

        if (clarification is not null)
            return new(true, clarification);

        string response;
        switch (intent)
        {
            case DemoIntent.PowerFirst:
                response = $"Первая солнечная строка вырабатывает {FirstPower:0} ватт. Напряжение {FirstVoltage:0.0} вольта, ток {FirstCurrent:0.00} ампера.";
                break;
            case DemoIntent.PowerSecond:
                response = $"Вторая солнечная строка вырабатывает {SecondPower:0} ватт. Напряжение {SecondVoltage:0.0} вольта, ток {SecondCurrent:0.00} ампера.";
                break;
            case DemoIntent.PowerTotal:
                response = $"Суммарная мощность виртуальной станции составляет {TotalPower:0} ватт. Первая строка даёт {FirstPower:0}, вторая — {SecondPower:0} ватт.";
                break;
            case DemoIntent.Voltage:
                response = $"Напряжение первой строки {FirstVoltage:0.0} вольта, второй — {SecondVoltage:0.0} вольта.";
                break;
            case DemoIntent.Current:
                response = $"Ток первой строки {FirstCurrent:0.00} ампера, второй — {SecondCurrent:0.00} ампера.";
                break;
            case DemoIntent.Temperature:
                response = $"Температура виртуального контроллера составляет {ControllerTemperature:0.0} градуса.";
                break;
            case DemoIntent.Status:
                response = $"Коммутатор {SwitchboardConnectedText}, шлюз {GatewayConnectedText}, оба датчика {SensorsConnectedText}. " +
                    (WarningActive ? "Есть одно демонстрационное предупреждение." : "Предупреждений нет.");
                break;
            case DemoIntent.LoadOn:
                DemoLoadEnabled = true;
                response = "Виртуальная тестовая нагрузка включена. Реальное оборудование не затронуто.";
                break;
            case DemoIntent.LoadOff:
                DemoLoadEnabled = false;
                response = "Виртуальная тестовая нагрузка выключена. Реальное оборудование не затронуто.";
                break;
            case DemoIntent.WarningReset:
                WarningActive = false;
                response = "Демонстрационное предупреждение сброшено.";
                break;
            case DemoIntent.WarningCreate:
                WarningActive = true;
                response = "Для проверки создано виртуальное предупреждение. На реальную станцию это не влияет.";
                break;
            case DemoIntent.Time:
                response = $"Демонстрационные часы показывают {DateTime.Now:HH:mm:ss}. Это время компьютера, не часы реального коммутатора.";
                break;
            case DemoIntent.Summary:
            case DemoIntent.Details:
                response = $"Сводка виртуальной станции: первая строка {FirstPower:0} ватт, вторая {SecondPower:0}, всего {TotalPower:0} ватт. " +
                    $"Напряжение {FirstVoltage:0.0} и {SecondVoltage:0.0} вольта, ток {FirstCurrent:0.00} и {SecondCurrent:0.00} ампера. " +
                    $"Температура контроллера {ControllerTemperature:0.0} градуса.";
                break;
            case DemoIntent.Repeat:
                response = _lastResponse;
                break;
            case DemoIntent.Help:
                response = "Я понимаю вопросы о мощности, напряжении, токе, температуре и состоянии станции. Можно задавать уточнения: «а вторая?», «а вместе?», «а ток?». Новые фразы можно обучать внизу демонстрационного блока.";
                break;
            case DemoIntent.Greeting:
                response = "Здравствуйте! Я Solar Voice. Могу рассказать о выработке, параметрах и состоянии виртуальной солнечной станции.";
                break;
            case DemoIntent.Thanks:
                response = "Пожалуйста! Если понадобится, расскажу о показателях станции.";
                break;
            default:
                response = "Я могу сообщить показатели виртуальной солнечной станции и выполнить демонстрационные команды.";
                break;
        }

        if (intent != DemoIntent.Repeat)
        {
            _lastIntent = intent;
            _lastResponse = response;
        }
        return new(true, response);
    }

    private static string GetIntentDescription(DemoIntent intent) => intent switch
    {
        DemoIntent.PowerFirst => "мощность первой строки",
        DemoIntent.PowerSecond => "мощность второй строки",
        DemoIntent.PowerTotal => "общая мощность",
        DemoIntent.Voltage => "напряжение",
        DemoIntent.Current => "ток",
        DemoIntent.Temperature => "температура",
        DemoIntent.Status => "состояние станции",
        DemoIntent.LoadOn => "включение виртуальной нагрузки",
        DemoIntent.LoadOff => "выключение виртуальной нагрузки",
        DemoIntent.WarningReset => "сброс виртуального предупреждения",
        DemoIntent.WarningCreate => "создание виртуального предупреждения",
        DemoIntent.Time => "время компьютера",
        DemoIntent.Summary => "сводка станции",
        DemoIntent.Help => "справка",
        DemoIntent.Repeat => "повтор предыдущего ответа",
        DemoIntent.Details => "подробная сводка",
        DemoIntent.Greeting => "приветствие",
        DemoIntent.Thanks => "ответ на благодарность",
        _ => intent.ToString()
    };
}

internal sealed class DemoCommandInterpreter
{
    private readonly string _trainingFile = Path.Combine(UpdaterService.DataDirectory, "Voice", "learned-commands.json");
    private readonly Dictionary<string, DemoIntent> _learned = new(StringComparer.OrdinalIgnoreCase);

    public DemoCommandInterpreter()
    {
        try
        {
            if (!File.Exists(_trainingFile)) return;
            var saved = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_trainingFile));
            if (saved is null) return;
            foreach (var item in saved)
                if (Enum.TryParse<DemoIntent>(item.Value, true, out var intent))
                    _learned[Normalize(item.Key)] = intent;
        }
        catch { _learned.Clear(); }
    }

    public bool Learn(string phrase, DemoIntent intent, out string message)
    {
        var normalized = Normalize(phrase);
        if (normalized.Length < 3)
        {
            message = "Фраза слишком короткая. Введите не менее трёх символов.";
            return false;
        }
        if (normalized.Length > 120)
        {
            message = "Фраза слишком длинная. Ограничение — 120 символов.";
            return false;
        }
        if (_learned.Count >= 500 && !_learned.ContainsKey(normalized))
        {
            message = "Достигнут предел в 500 пользовательских фраз.";
            return false;
        }

        _learned[normalized] = intent;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_trainingFile)!);
            var data = _learned.ToDictionary(item => item.Key, item => item.Value.ToString());
            var temporary = _trainingFile + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, _trainingFile, overwrite: true);
            message = "Фраза сохранена в локальный файл обучения.";
            return true;
        }
        catch (Exception ex)
        {
            _learned.Remove(normalized);
            message = $"Не удалось сохранить фразу: {ex.Message}";
            return false;
        }
    }

    public bool TryResolve(string input, DemoIntent? previous, out DemoIntent intent, out string? clarification)
    {
        var command = Normalize(input);
        clarification = null;
        intent = default;
        if (command.Length == 0) return false;

        foreach (var item in _learned.OrderByDescending(x => x.Key.Length))
        {
            if (command == item.Key || command.Contains(item.Key, StringComparison.Ordinal))
            {
                intent = item.Value;
                return true;
            }
        }

        if (Has(command, "повтори", "повторить", "еще раз", "ещё раз")) { intent = DemoIntent.Repeat; return true; }
        if (Has(command, "подробнее", "расскажи подробнее", "поподробнее")) { intent = DemoIntent.Details; return true; }
        if (Has(command, "привет", "здравствуй", "доброе утро", "добрый день")) { intent = DemoIntent.Greeting; return true; }
        if (Has(command, "спасибо", "благодарю")) { intent = DemoIntent.Thanks; return true; }
        if (Has(command, "помощь", "что умеешь", "какие команды", "команды")) { intent = DemoIntent.Help; return true; }

        if (Has(command, "включи", "включить", "активируй", "запусти") && Has(command, "нагруз", "потребител"))
        { intent = DemoIntent.LoadOn; return true; }
        if (Has(command, "выключи", "выключить", "отключи", "останови") && Has(command, "нагруз", "потребител"))
        { intent = DemoIntent.LoadOff; return true; }
        if (Has(command, "сброс", "убери", "очисти") && Has(command, "предупреж", "ошибк", "авари"))
        { intent = DemoIntent.WarningReset; return true; }
        if (Has(command, "создай", "имитируй", "вызови") && Has(command, "предупреж", "ошибк", "авари"))
        { intent = DemoIntent.WarningCreate; return true; }

        if (Has(command, "температур", "насколько горяч", "нагрев")) { intent = DemoIntent.Temperature; return true; }
        if (Has(command, "состояни", "связ", "датчик", "неисправ", "проблем", "ошибк", "предупреж", "авари")) { intent = DemoIntent.Status; return true; }
        if (Has(command, "напряж", "вольт")) { intent = DemoIntent.Voltage; return true; }
        if (Has(command, "ток", "ампер")) { intent = DemoIntent.Current; return true; }
        if (Has(command, "врем", "который час", "сколько времени", "часы")) { intent = DemoIntent.Time; return true; }

        if (Has(command, "а вторая", "а вторую", "а второй", "вторую"))
        {
            intent = previous switch
            {
                DemoIntent.Voltage => DemoIntent.Voltage,
                DemoIntent.Current => DemoIntent.Current,
                _ => DemoIntent.PowerSecond
            };
            return true;
        }
        if (Has(command, "а первая", "а первую", "а первой", "первую"))
        {
            intent = previous switch
            {
                DemoIntent.Voltage => DemoIntent.Voltage,
                DemoIntent.Current => DemoIntent.Current,
                _ => DemoIntent.PowerFirst
            };
            return true;
        }
        if (Has(command, "а вместе", "а обе", "а общая", "а всего")) { intent = DemoIntent.PowerTotal; return true; }
        if (Has(command, "а ток")) { intent = DemoIntent.Current; return true; }
        if (Has(command, "а напряжение")) { intent = DemoIntent.Voltage; return true; }
        if (Has(command, "а температура")) { intent = DemoIntent.Temperature; return true; }
        if (Has(command, "а состояние", "а связь")) { intent = DemoIntent.Status; return true; }

        var first = Has(command, "перв", "одна", "один", "номер один", "строка 1");
        var second = Has(command, "втор", "две", "два", "номер два", "строка 2");
        var total = Has(command, "вместе", "общ", "суммар", "итог", "обе", "всего");
        var asksPower = Has(command, "мощност", "выработ", "генер", "ватт", "дает", "даёт", "производ") ||
                        (Has(command, "сколько", "что там") && Has(command, "солнеч", "панел", "строк", "вырабатывает"));
        if (asksPower && Has(command, "станц")) total = true;

        if (asksPower || first || second || total)
        {
            if (total || (first && second)) { intent = DemoIntent.PowerTotal; return true; }
            if (first) { intent = DemoIntent.PowerFirst; return true; }
            if (second) { intent = DemoIntent.PowerSecond; return true; }
            if (previous == DemoIntent.PowerFirst || previous == DemoIntent.PowerSecond)
            {
                clarification = "Уточните, какую строку показать: первую, вторую или обе вместе?";
                return true;
            }
            if (previous is DemoIntent.Voltage or DemoIntent.Current)
            {
                clarification = "Вы хотите узнать мощность первой строки, второй или обеих вместе?";
                return true;
            }
            clarification = "Могу показать мощность первой строки, второй или общую выработку. Какую именно?";
            return true;
        }

        if (Has(command, "сводк", "все показател", "все параметры", "расскажи о станции")) { intent = DemoIntent.Summary; return true; }

        return false;
    }

    private static bool Has(string value, params string[] fragments) =>
        fragments.Any(fragment => value.Contains(fragment, StringComparison.Ordinal));

    private static string Normalize(string value)
    {
        var normalized = value.Trim().ToLowerInvariant().Replace('ё', 'е');
        normalized = Regex.Replace(normalized, @"[^\p{L}\p{N}\s]", " ");
        return Regex.Replace(normalized, @"\s+", " ").Trim();
    }
}

internal sealed record DemoCommandResult(bool Recognized, string Response);
