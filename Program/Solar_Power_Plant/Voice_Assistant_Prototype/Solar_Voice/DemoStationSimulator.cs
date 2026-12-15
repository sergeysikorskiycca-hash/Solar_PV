using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;

namespace SolarVoice;

public partial class MainWindow
{
    private readonly DemoStationSimulator _demoStation = new();
    private object? _demoSpeechVoice;

    private void InitializeDemoMode()
    {
        DemoCommandTextBox.Text = "Сколько сейчас вырабатывает первая строка?";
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

    private void ProcessDemoCommand(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return;
        DemoCommandTextBox.Text = command;
        var result = _demoStation.Execute(command);
        DemoResponseTextBlock.Text = result.Response;
        UpdateDemoTelemetryDisplay();
        StatusTextBlock.Text = result.Recognized
            ? "Демо-команда обработана. Реальная станция и оборудование не затрагивались."
            : "Команда не найдена в демо-режиме. Нажмите «Примеры команд» или сформулируйте запрос иначе.";
        if (result.Recognized) SpeakDemoResponse(result.Response);
    }

    private void ShowDemoCommands_Click(object sender, RoutedEventArgs e)
    {
        DemoResponseTextBlock.Text =
            "Попробуйте сказать или ввести:\n" +
            "• Сколько вырабатывает первая строка?\n" +
            "• Сколько вырабатывает вторая строка?\n" +
            "• Какая общая мощность станции?\n" +
            "• Покажи напряжение и ток.\n" +
            "• Какая температура контроллера?\n" +
            "• Как состояние датчиков и связи?\n" +
            "• Включи тестовую нагрузку.\n" +
            "• Выключи тестовую нагрузку.\n" +
            "• Сбрось тестовое предупреждение.";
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

internal sealed class DemoStationSimulator
{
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

    public DemoCommandResult Execute(string input)
    {
        var command = Regex.Replace(input.Trim().ToLowerInvariant().Replace('ё', 'е'), @"[^\p{L}\p{N}\s]", " ");
        command = Regex.Replace(command, @"\s+", " ");

        if (command.Contains("помощ") || command.Contains("примеры команд") || command == "команды")
            return new(true, "Я могу сообщить выработку обеих строк, напряжение, ток, температуру и состояние связи. Также можно включать и выключать только виртуальную тестовую нагрузку.");

        if (command.Contains("включи") && command.Contains("нагруз"))
        {
            DemoLoadEnabled = true;
            return new(true, "Виртуальная тестовая нагрузка включена. Это только изменение демонстрационного состояния, реальное оборудование не затронуто.");
        }

        if ((command.Contains("выключи") || command.Contains("отключи")) && command.Contains("нагруз"))
        {
            DemoLoadEnabled = false;
            return new(true, "Виртуальная тестовая нагрузка выключена. Реальное оборудование не затронуто.");
        }

        if (command.Contains("сброс") && command.Contains("предупреж"))
        {
            WarningActive = false;
            return new(true, "Демонстрационное предупреждение сброшено.");
        }

        if ((command.Contains("создай") || command.Contains("имитируй") || command.Contains("покажи")) && command.Contains("предупреж"))
        {
            WarningActive = true;
            return new(true, "Для проверки создано виртуальное предупреждение. На реальную станцию это не влияет.");
        }

        if (command.Contains("температур"))
            return new(true, $"Температура виртуального контроллера составляет {ControllerTemperature:0.0} градуса.");

        if (command.Contains("состояни") || command.Contains("связ") || command.Contains("датчик"))
        {
            var warning = WarningActive ? " Есть одно демонстрационное предупреждение." : " Предупреждений нет.";
            return new(true, $"Коммутатор подключён, шлюз на связи, оба датчика доступны.{warning}");
        }

        if (command.Contains("напряж"))
            return new(true, $"Напряжение первой строки {FirstVoltage:0.0} вольта, второй — {SecondVoltage:0.0} вольта.");

        if (command.Contains("ток"))
            return new(true, $"Ток первой строки {FirstCurrent:0.00} ампера, второй — {SecondCurrent:0.00} ампера.");

        if (command.Contains("перв") || command.Contains("строка 1") || command.Contains("строки один"))
            return new(true, $"Первая солнечная строка вырабатывает {FirstPower:0} ватт. Напряжение {FirstVoltage:0.0} вольта, ток {FirstCurrent:0.00} ампера.");

        if (command.Contains("втор") || command.Contains("строка 2") || command.Contains("строки два"))
            return new(true, $"Вторая солнечная строка вырабатывает {SecondPower:0} ватт. Напряжение {SecondVoltage:0.0} вольта, ток {SecondCurrent:0.00} ампера.");

        if (command.Contains("общ") || command.Contains("итог") || command.Contains("всего") ||
            command.Contains("мощност") || command.Contains("выработ") || command.Contains("генер"))
            return new(true, $"Суммарная мощность виртуальной станции составляет {TotalPower:0} ватт. Первая строка даёт {FirstPower:0}, вторая — {SecondPower:0} ватт.");

        if (command.Contains("врем") || command.Contains("час"))
            return new(true, $"Демонстрационные часы показывают {DateTime.Now:HH:mm:ss}. Это время компьютера, не часы реального коммутатора.");

        if (command.Contains("сводк") || command.Contains("показател") || command.Contains("станци"))
            return new(true, $"Сводка виртуальной станции: первая строка {FirstPower:0} ватт, вторая {SecondPower:0} ватт, всего {TotalPower:0} ватт. Температура контроллера {ControllerTemperature:0.0} градуса.");

        return new(false, "Пока не понимаю эту команду. В деморежиме доступны запросы выработки, напряжения, тока, температуры, состояния связи и две безопасные виртуальные команды управления.");
    }
}

internal sealed record DemoCommandResult(bool Recognized, string Response);
