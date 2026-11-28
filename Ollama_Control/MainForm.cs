using System.Diagnostics;
using System.Drawing;

namespace OllamaControl;

internal sealed class MainForm : Form
{
    private readonly AppSettings cfg = AppSettings.Load();
    private readonly OllamaClient api = new();
    private readonly MenuStrip menu = new();
    private readonly TextBox address = new() { Width = 220 };
    private readonly TextBox keep = new() { Width = 70 };
    private readonly ComboBox models = new() { Width = 280, DropDownStyle = ComboBoxStyle.DropDownList, DrawMode = DrawMode.OwnerDrawFixed };
    private readonly TextBox selectedModel = CopyableTextBox(280, 25);
    private readonly TextBox installedModelsText = CopyableTextBox(420, 210, true);
    private readonly RichTextBox running = new() { ReadOnly = true, DetectUrls = false, BorderStyle = BorderStyle.FixedSingle, ScrollBars = RichTextBoxScrollBars.Vertical, WordWrap = false, TabStop = true };
    private List<string> activeModels = new();
    private readonly TextBox log = CopyableTextBox(0, 0, true);
    private readonly TextBox status = CopyableTextBox(180, 25);

    public MainForm()
    {
        Text = "Ollama Control";
        Width = 820;
        Height = 760;
        MinimumSize = new Size(700, 680);
        StartPosition = FormStartPosition.CenterScreen;

        address.Text = cfg.ApiUrl;
        keep.Text = cfg.KeepAlive;
        status.Text = "Не подключено";

        BuildUi();
        Theme();
        models.SelectedIndexChanged += async (_, _) => await RefreshSelectedModelInfo();
        running.LinkClicked += async (_, e) =>
        {
            var model = e.LinkText;
            if (!activeModels.Contains(model, StringComparer.OrdinalIgnoreCase)) return;
            await ShowModelChat(model);
        };
        models.DrawItem += DrawModelItem;
        Shown += async (_, _) => await RefreshAll();
    }

    private static TextBox CopyableTextBox(int width, int height, bool multiline = false)
    {
        var box = new TextBox
        {
            Width = width,
            Height = height,
            Multiline = multiline,
            ReadOnly = true,
            BorderStyle = BorderStyle.FixedSingle,
            ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None,
            WordWrap = false,
            TabStop = true
        };

        var contextMenu = new ContextMenuStrip();
        contextMenu.Items.Add("Копировать", null, (_, _) => box.Copy());
        contextMenu.Items.Add("Выделить всё", null, (_, _) => { box.Focus(); box.SelectAll(); });
        box.ContextMenuStrip = contextMenu;
        box.KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.A) { box.SelectAll(); e.SuppressKeyPress = true; }
            if (e.Control && e.KeyCode == Keys.C) { box.Copy(); e.SuppressKeyPress = true; }
        };
        return box;
    }

    private static TextBox SectionTitle(string caption) =>
        CopyableTextBox(180, 25).Also(x =>
        {
            x.Text = caption;
            x.BorderStyle = BorderStyle.None;
            x.Margin = new Padding(3, 5, 3, 2);
        });

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12),
            ColumnCount = 1,
            RowCount = 10
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 210));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        var settings = new ToolStripMenuItem("Настройки");
        settings.DropDownItems.Add("Цвета интерфейса...", null, (_, _) => EditColors());
        menu.Items.Add(settings);
        var monitor = new ToolStripMenuItem("Мониторинг");
        monitor.DropDownItems.Add("Открыть мониторинг ИИ", null, (_, _) => new MonitorForm(address.Text.Trim(), cfg).Show(this));
        menu.Items.Add(monitor);
        var system = new ToolStripMenuItem("Система");
        system.DropDownItems.Add("Проверить обновления программы", null, async (_, _) => await UpdateManager.CheckAsync(this));
        menu.Items.Add(system);
        menu.Dock = DockStyle.Fill;
        root.Controls.Add(menu, 0, 0);

        var top = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        top.Controls.Add(CopyableTextBox(105, 25).Also(x => x.Text = "Адрес Ollama:"));
        top.Controls.Add(address);
        top.Controls.Add(Btn("Проверить", RefreshAll));
        top.Controls.Add(status);
        root.Controls.Add(top, 0, 1);

        var actions = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            Padding = new Padding(0, 10, 0, 8)
        };
        actions.Controls.Add(CopyableTextBox(60, 25).Also(x => x.Text = "Модель:"));
        actions.Controls.Add(models);
        actions.Controls.Add(Btn("Обновить списки", RefreshAll));
        actions.Controls.Add(Btn("Сведения о модели", ShowModelDetails));
        actions.Controls.Add(CopyableTextBox(55, 25).Also(x => x.Text = "Время:"));
        actions.Controls.Add(keep);
        actions.Controls.Add(Btn("Загрузить", LoadSelected));
        actions.Controls.Add(Btn("Выгрузить", StopSelected));
        actions.Controls.Add(Btn("Выгрузить все", StopAll));
        actions.Controls.Add(Btn("OpenCode", LaunchOpenCode));
        root.Controls.Add(actions, 0, 2);

        root.Controls.Add(SectionTitle("Выбранная модель:"), 0, 3);
        selectedModel.Dock = DockStyle.Fill;
        root.Controls.Add(selectedModel, 0, 4);

        root.Controls.Add(SectionTitle("Все модели:"), 0, 5);
        installedModelsText.Dock = DockStyle.Fill;
        root.Controls.Add(installedModelsText, 0, 6);

        var runningTitle = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        runningTitle.Controls.Add(SectionTitle("Модели в памяти:"));
        runningTitle.Controls.Add(Btn("Обновить модели в памяти", RefreshRunning));
        root.Controls.Add(runningTitle, 0, 7);
        running.Dock = DockStyle.Fill;
        root.Controls.Add(running, 0, 8);

        log.Dock = DockStyle.Fill;
        root.Controls.Add(log, 0, 9);
    }

    private Button Btn(string caption, Func<Task> action)
    {
        var button = new Button { Text = caption, AutoSize = true, Padding = new Padding(7, 5, 7, 5) };
        button.Click += async (_, _) =>
        {
            try { await action(); }
            catch (Exception e) { Write("Ошибка: " + e.Message); }
        };
        return button;
    }

    private void Theme()
    {
        BackColor = ColorTranslator.FromHtml(cfg.WindowBackground);
        ForeColor = ColorTranslator.FromHtml(cfg.TextPrimary);
        ApplyTheme(this);
        menu.BackColor = ColorTranslator.FromHtml(cfg.WindowBackground);
        menu.ForeColor = ColorTranslator.FromHtml(cfg.TextPrimary);
        running.BackColor = ColorTranslator.FromHtml(cfg.TextBackground);
        running.ForeColor = ColorTranslator.FromHtml(cfg.TextPrimary);
        log.BackColor = ColorTranslator.FromHtml(cfg.TextBackground);
        log.ForeColor = ColorTranslator.FromHtml(cfg.TextPrimary);
        address.BackColor = keep.BackColor = ColorTranslator.FromHtml(cfg.InputBackground);
        selectedModel.BackColor = ColorTranslator.FromHtml(cfg.SelectedModelBackground);
        address.ForeColor = keep.ForeColor = ColorTranslator.FromHtml(cfg.TextPrimary);
    }

    private void DrawModelItem(object? sender, DrawItemEventArgs e)
    {
        e.DrawBackground();
        if (e.Index >= 0)
        {
            using var background = new SolidBrush(ColorTranslator.FromHtml(cfg.ModelListBackground));
            using var foreground = new SolidBrush(ColorTranslator.FromHtml(cfg.TextPrimary));
            e.Graphics.FillRectangle(background, e.Bounds);
            var value = models.Items[e.Index]?.ToString() ?? "";
            TextRenderer.DrawText(e.Graphics, value, e.Font, e.Bounds, foreground.Color,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
        e.DrawFocusRectangle();
    }

    private void ApplyTheme(Control parent)
    {
        foreach (Control control in parent.Controls)
        {
            control.ForeColor = ColorTranslator.FromHtml(cfg.TextPrimary);
            control.BackColor = ColorTranslator.FromHtml(
                control is Button ? cfg.ButtonBackground :
                control is TextBox textBox ? (textBox.ReadOnly ? cfg.TextBackground : cfg.InputBackground) :
                control is ComboBox ? cfg.InputBackground :
                cfg.PanelBackground);
            if (control is Button button)
            {
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderColor = ColorTranslator.FromHtml(cfg.ButtonBorderColor);
                button.FlatAppearance.BorderSize = 1;
            }
            ApplyTheme(control);
        }
    }

    private void EditColors()
    {
        var dialog = new Form
        {
            Text = "Цвета интерфейса",
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            ClientSize = new Size(390, 435),
            BackColor = ColorTranslator.FromHtml(cfg.WindowBackground),
            ForeColor = ColorTranslator.FromHtml(cfg.TextPrimary)
        };

        var colors = new (string Label, Func<string> Get, Action<string> Set)[]
        {
            ("Фон окна", () => cfg.WindowBackground, value => cfg.WindowBackground = value),
            ("Фон панелей", () => cfg.PanelBackground, value => cfg.PanelBackground = value),
            ("Фон полей ввода", () => cfg.InputBackground, value => cfg.InputBackground = value),
            ("Фон списка моделей", () => cfg.ModelListBackground, value => cfg.ModelListBackground = value),
            ("Фон выбранной модели", () => cfg.SelectedModelBackground, value => cfg.SelectedModelBackground = value),
            ("Фон кнопок", () => cfg.ButtonBackground, value => cfg.ButtonBackground = value),
            ("Контур кнопок", () => cfg.ButtonBorderColor, value => cfg.ButtonBorderColor = value),
            ("Фон информационных полей", () => cfg.TextBackground, value => cfg.TextBackground = value),
            ("Основной цвет текста", () => cfg.TextPrimary, value => cfg.TextPrimary = value)
        };
        var selectedColors = colors.Select(item => item.Get()).ToArray();

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12),
            ColumnCount = 2,
            RowCount = colors.Length + 1,
            BackColor = dialog.BackColor
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 115));

        for (var i = 0; i < colors.Length; i++)
        {
            var index = i;
            var label = new Label
            {
                Text = colors[index].Label,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                ForeColor = dialog.ForeColor,
                Margin = new Padding(3, 9, 3, 9)
            };
            var colorButton = new Button
            {
                Text = selectedColors[index],
                Width = 105,
                Height = 28,
                BackColor = ColorTranslator.FromHtml(selectedColors[index]),
                ForeColor = dialog.ForeColor,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(3, 3, 3, 3)
            };
            colorButton.Click += (_, _) =>
            {
                if (!PickColor(dialog, ColorTranslator.FromHtml(selectedColors[index]), out var pickedColor)) return;
                selectedColors[index] = ToHtmlColor(pickedColor);
                colorButton.Text = selectedColors[index];
                colorButton.BackColor = pickedColor;
            };
            layout.Controls.Add(label);
            layout.Controls.Add(colorButton);
        }

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            WrapContents = false
        };
        var ok = new Button { Text = "Сохранить", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, AutoSize = true };
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);
        layout.Controls.Add(buttons, 0, colors.Length);
        layout.SetColumnSpan(buttons, 2);
        dialog.Controls.Add(layout);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;

        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        for (var i = 0; i < colors.Length; i++)
            colors[i].Set(selectedColors[i]);
        cfg.Save();
        Theme();
    }

    private bool PickColor(IWin32Window owner, Color initialColor, out Color selectedColor)
    {
        using var picker = new ColorDialog
        {
            Color = initialColor,
            FullOpen = true,
            CustomColors = cfg.CustomColors
        };

        var result = picker.ShowDialog(owner);

        // Сохраняем палитру даже если пользователь закрыл выбор цвета кнопкой «Отмена».
        var updatedPalette = picker.CustomColors ?? Array.Empty<int>();
        if (!cfg.CustomColors.SequenceEqual(updatedPalette))
        {
            cfg.CustomColors = updatedPalette.ToArray();
            cfg.Save();
        }

        selectedColor = picker.Color;
        return result == DialogResult.OK;
    }

    private static string ToHtmlColor(Color color) =>
        "#" + color.R.ToString("X2") + color.G.ToString("X2") + color.B.ToString("X2");

    private async Task RefreshAll()
    {
        api.BaseUrl = address.Text.Trim();
        cfg.ApiUrl = api.BaseUrl;
        cfg.KeepAlive = keep.Text.Trim();
        cfg.Save();

        var version = await api.VersionAsync();
        var installed = await api.ModelsAsync("/api/tags");
        var active = await api.ModelsAsync("/api/ps");

        models.Items.Clear();
        models.Items.AddRange(installed.Cast<object>().ToArray());
        installedModelsText.Text = string.Join(Environment.NewLine, installed);
        if (models.Items.Count > 0) models.SelectedIndex = 0;
        else selectedModel.Clear();

        status.Text = "Ollama " + version + " · подключено";
        UpdateRunningDisplay(active);
        Write("Моделей: " + installed.Count + "; в памяти: " + active.Count);
    }

    private async Task RefreshSelectedModelInfo()
    {
        var model = Selected;
        selectedModel.Text = model;
        if (string.IsNullOrWhiteSpace(model)) return;

        try
        {
            var quantization = await api.QuantizationAsync(model);
            if (Selected == model)
                selectedModel.Text = model + "  |  Квантование: " + quantization;
        }
        catch
        {
            if (Selected == model)
                selectedModel.Text = model + "  |  Квантование: неизвестно";
        }
    }

    private string Selected => models.SelectedItem?.ToString() ?? "";

    private async Task ShowModelDetails()
    {
        api.BaseUrl = address.Text.Trim();

        var installed = await api.ModelsAsync("/api/tags");
        var active = await api.ModelsAsync("/api/ps");
        using var dialog = new ModelDetailsForm(api, cfg, installed, active, Selected);
        dialog.ShowDialog(this);
    }

    private Task ShowModelChat(string model)
    {
        if (string.IsNullOrWhiteSpace(model)) return Task.CompletedTask;

        api.BaseUrl = address.Text.Trim();
        using var dialog = new ModelChatForm(api, cfg, model);
        dialog.ShowDialog(this);
        return Task.CompletedTask;
    }

    private async Task LoadSelected()
    {
        if (Selected.Length == 0) return;
        await api.LoadAsync(Selected, keep.Text.Trim());
        Write("Загрузка: " + Selected);
        await RefreshRunning();
    }

    private async Task StopSelected()
    {
        if (Selected.Length == 0) return;
        await api.StopAsync(Selected);
        Write("Выгрузка: " + Selected);
        await RefreshRunning();
    }

    private async Task StopAll()
    {
        if (MessageBox.Show("Выгрузить все модели из памяти?", "Подтверждение",
            MessageBoxButtons.YesNo) != DialogResult.Yes) return;

        foreach (var model in activeModels.ToArray())
            await api.StopAsync(model);

        Write("Отправлены команды выгрузки.");
        await RefreshRunning();
    }

    private async Task RefreshRunning()
    {
        var active = await api.ModelsAsync("/api/ps");
        UpdateRunningDisplay(active);
    }

    private void UpdateRunningDisplay(List<string> modelsInMemory)
    {
        activeModels = modelsInMemory
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var rtf = new System.Text.StringBuilder();
        rtf.Append(@"{\rtf1\ansi\deff0{\fonttbl{\f0\fnil Segoe UI;}}\fs18 ");
        rtf.Append("Загружено моделей: ").Append(activeModels.Count).Append(@"\line\line ");
        foreach (var model in activeModels)
        {
            var escaped = model.Replace(@"\", @"\\").Replace("{", @"\{").Replace("}", @"\}");
            rtf.Append(@"{\field{\*\fldinst HYPERLINK """);
            rtf.Append(escaped);
            rtf.Append(@"""}{\fldrslt\ul\cf1 ");
            rtf.Append(escaped);
            rtf.Append(@"}}\line ");
        }
        rtf.Append("}");
        running.Rtf = rtf.ToString();
    }

    private Task LaunchOpenCode()
    {
        Process.Start(new ProcessStartInfo("opencode") { UseShellExecute = true });
        Write("Запуск OpenCode.");
        return Task.CompletedTask;
    }

    private void Write(string message) =>
        log.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message + Environment.NewLine);
}

internal static class ControlExtensions
{
    public static T Also<T>(this T control, Action<T> configure) where T : Control
    {
        configure(control);
        return control;
    }
}


internal sealed class ModelDetailsForm : Form
{
    private readonly OllamaClient api;
    private readonly AppSettings cfg;
    private readonly ComboBox modelList = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 430 };
    private readonly TextBox details = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Both,
        WordWrap = false,
        Font = new Font("Consolas", 9),
        BorderStyle = BorderStyle.FixedSingle
    };
    private readonly Label state = new() { AutoSize = true, Padding = new Padding(6, 7, 0, 0) };
    private readonly Button refresh = new() { Text = "Обновить сведения", AutoSize = true };
    private bool loading;

    public ModelDetailsForm(
        OllamaClient client,
        AppSettings settings,
        IEnumerable<string> installed,
        IEnumerable<string> active,
        string selected)
    {
        api = client;
        cfg = settings;
        Text = "Сведения о модели";
        Width = 900;
        Height = 680;
        MinimumSize = new Size(650, 450);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = ColorTranslator.FromHtml(cfg.WindowBackground);
        ForeColor = ColorTranslator.FromHtml(cfg.TextPrimary);

        var activeSet = new HashSet<string>(active, StringComparer.OrdinalIgnoreCase);
        var names = installed.Concat(active)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var top = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(10),
            WrapContents = false
        };
        top.Controls.Add(new Label
        {
            Text = "Модель:",
            AutoSize = true,
            Padding = new Padding(3, 7, 3, 0),
            ForeColor = ForeColor
        });
        top.Controls.Add(modelList);
        top.Controls.Add(refresh);
        top.Controls.Add(state);

        details.BackColor = ColorTranslator.FromHtml(cfg.TextBackground);
        details.ForeColor = ColorTranslator.FromHtml(cfg.TextPrimary);
        refresh.FlatStyle = FlatStyle.Flat;
        refresh.BackColor = ColorTranslator.FromHtml(cfg.ButtonBackground);
        refresh.ForeColor = ColorTranslator.FromHtml(cfg.TextPrimary);
        refresh.FlatAppearance.BorderColor = ColorTranslator.FromHtml(cfg.ButtonBorderColor);
        refresh.FlatAppearance.BorderSize = 1;

        Controls.Add(details);
        Controls.Add(top);

        foreach (var name in names)
            modelList.Items.Add(name);

        var initial = names.FirstOrDefault(x => string.Equals(x, selected, StringComparison.OrdinalIgnoreCase))
                      ?? names.FirstOrDefault(x => activeSet.Contains(x))
                      ?? names.FirstOrDefault();
        if (initial is not null) modelList.SelectedItem = initial;

        modelList.SelectedIndexChanged += async (_, _) => await LoadDetails();
        refresh.Click += async (_, _) => await LoadDetails();
        Shown += async (_, _) => await LoadDetails();
    }

    private async Task LoadDetails()
    {
        if (loading || IsDisposed) return;
        var model = modelList.SelectedItem?.ToString();
        if (string.IsNullOrWhiteSpace(model)) return;

        loading = true;
        refresh.Enabled = false;
        state.Text = "Загрузка…";
        details.Text = "Получение сведений о модели…";
        try
        {
            var modelInfo = await api.ModelDetailsAsync(model);
            var runtimeInfo = await api.RunningModelDetailsAsync(model);
            details.Text =
                "МОДЕЛЬ: " + model + Environment.NewLine +
                new string('=', 80) + Environment.NewLine +
                "СВЕДЕНИЯ О МОДЕЛИ (Ollama /api/show)" + Environment.NewLine +
                modelInfo + Environment.NewLine + Environment.NewLine +
                "СОСТОЯНИЕ В ПАМЯТИ (Ollama /api/ps)" + Environment.NewLine +
                runtimeInfo;
            state.Text = runtimeInfo.StartsWith("Модель сейчас не загружена", StringComparison.Ordinal)
                ? "Не загружена"
                : "Загружена";
        }
        catch (Exception ex)
        {
            details.Text = "Не удалось получить сведения о модели:" + Environment.NewLine + ex.Message;
            state.Text = "Ошибка";
        }
        finally
        {
            loading = false;
            if (!IsDisposed) refresh.Enabled = true;
        }
    }
}


internal sealed class ModelChatForm : Form
{
    private readonly OllamaClient api;
    private readonly string model;
    private readonly List<(string Role, string Content)> history = new();
    private readonly TextBox conversation = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        WordWrap = true
    };
    private readonly TextBox prompt = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        Height = 76,
        ScrollBars = ScrollBars.Vertical
    };
    private readonly Button send = new() { Text = "Отправить", AutoSize = true };
    private readonly Label state = new() { AutoSize = true, Padding = new Padding(6, 7, 0, 0) };

    public ModelChatForm(OllamaClient client, AppSettings settings, string selectedModel)
    {
        api = client;
        model = selectedModel;
        Text = "Чат с моделью — " + model;
        Width = 850;
        Height = 650;
        MinimumSize = new Size(600, 420);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = ColorTranslator.FromHtml(settings.WindowBackground);
        ForeColor = ColorTranslator.FromHtml(settings.TextPrimary);

        conversation.BackColor = ColorTranslator.FromHtml(settings.TextBackground);
        conversation.ForeColor = ColorTranslator.FromHtml(settings.TextPrimary);
        prompt.BackColor = ColorTranslator.FromHtml(settings.InputBackground);
        prompt.ForeColor = ColorTranslator.FromHtml(settings.TextPrimary);
        send.BackColor = ColorTranslator.FromHtml(settings.ButtonBackground);
        send.ForeColor = ColorTranslator.FromHtml(settings.TextPrimary);
        send.FlatStyle = FlatStyle.Flat;
        send.FlatAppearance.BorderColor = ColorTranslator.FromHtml(settings.ButtonBorderColor);

        var header = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8) };
        header.Controls.Add(new Label
        {
            Text = "Модель: " + model,
            AutoSize = true,
            ForeColor = ForeColor,
            Padding = new Padding(3, 7, 3, 0)
        });
        header.Controls.Add(state);

        var bottom = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            Padding = new Padding(8),
            ColumnCount = 2,
            RowCount = 1
        };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(prompt, 0, 0);
        bottom.Controls.Add(send, 1, 0);

        Controls.Add(conversation);
        Controls.Add(bottom);
        Controls.Add(header);

        send.Click += async (_, _) => await SendMessage();
        prompt.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && e.Control)
            {
                e.SuppressKeyPress = true;
                await SendMessage();
            }
        };
        Shown += (_, _) =>
        {
            prompt.Focus();
            state.Text = "Готов к общению";
            Append("Система", "Соединение напрямую с Ollama. Если модель не загружена, Ollama загрузит её при первом сообщении.");
        };
    }

    private async Task SendMessage()
    {
        var text = prompt.Text.Trim();
        if (text.Length == 0 || !send.Enabled) return;

        prompt.Clear();
        history.Add(("user", text));
        Append("Вы", text);
        send.Enabled = false;
        state.Text = "Модель отвечает…";
        try
        {
            var answer = await api.ChatAsync(model, history);
            history.Add(("assistant", answer));
            Append(model, answer);
            state.Text = "Готов";
        }
        catch (Exception ex)
        {
            history.RemoveAt(history.Count - 1);
            Append("Ошибка", ex.Message);
            state.Text = "Ошибка запроса";
        }
        finally
        {
            send.Enabled = true;
            prompt.Focus();
        }
    }

    private void Append(string speaker, string text)
    {
        conversation.AppendText(speaker + ":" + Environment.NewLine + text + Environment.NewLine + Environment.NewLine);
        conversation.SelectionStart = conversation.TextLength;
        conversation.ScrollToCaret();
    }
}
