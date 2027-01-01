using System.Diagnostics;
using System.Drawing;

namespace OllamaControl;

internal sealed class MainForm : Form
{
    private readonly AppSettings settings = AppSettings.Load();
    private readonly OllamaServerManager manager = new();
    private readonly ListBox servers = new() { Dock = DockStyle.Fill };
    private readonly ComboBox backend = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox name = Field(), host = Field(), device = Field(), model = Field(), context = Field(), keep = Field(), parallel = Field();
    private readonly ComboBox kv = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox flash = new() { Text = "Flash Attention" }, autoStart = new() { Text = "Автозапуск профиля" };
    private readonly TextBox log = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 9) };
    private readonly Label status = new() { AutoSize = true, Text = "Готово" };
    private bool loading;

    public MainForm()
    {
        Text = "Ollama Control — Local AI Manager"; Width = 1120; Height = 790; MinimumSize = new Size(900, 620);
        StartPosition = FormStartPosition.CenterScreen; Font = new Font("Segoe UI", 9.5f);
        BackColor = Color.FromArgb(25, 28, 34); ForeColor = Color.FromArgb(232, 236, 242);
        backend.Items.AddRange(new object[] { "Vulkan", "CUDA", "CPU" }); kv.Items.AddRange(new object[] { "f16", "q8_0", "q4_0" });
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 2, RowCount = 3 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 245)); root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 72)); root.RowStyles.Add(new RowStyle(SizeType.Percent, 28)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32)); Controls.Add(root);
        var left = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3 }; left.RowStyles.Add(new RowStyle(SizeType.Absolute, 38)); left.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); left.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        left.Controls.Add(new Label { Text = "ПРОФИЛИ СЕРВЕРОВ", Dock = DockStyle.Fill, Font = new Font("Segoe UI Semibold", 11), TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
        left.Controls.Add(servers, 0, 1); var sb = new FlowLayoutPanel { Dock = DockStyle.Fill }; sb.Controls.Add(Btn("Добавить", AddProfile)); sb.Controls.Add(Btn("Удалить", RemoveProfile)); left.Controls.Add(sb, 0, 2); root.Controls.Add(left, 0, 0);
        var right = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 2, RowCount = 12, AutoScroll = true };
        right.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 165)); right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Row(right,0,"Название",name); Row(right,1,"Адрес / порт",host); Row(right,2,"Backend",backend); Row(right,3,"Индекс GPU",device); Row(right,4,"Модель",model);
        Row(right,5,"Контекст",context); Row(right,6,"Удержание",keep); Row(right,7,"Параллельные запросы",parallel); Row(right,8,"Тип KV-cache",kv); Row(right,9,"",flash); Row(right,10,"",autoStart);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true }; actions.Controls.Add(Btn("Обнаружить GPU",DiscoverGpu)); actions.Controls.Add(Btn("Сохранить профиль",SaveProfile)); actions.Controls.Add(Btn("Запустить",StartServer)); actions.Controls.Add(Btn("Остановить",StopServer)); actions.Controls.Add(Btn("Список моделей",RefreshModels)); actions.Controls.Add(Btn("Скачать модель",PullModel)); actions.Controls.Add(Btn("Загрузить в VRAM",LoadModel)); actions.Controls.Add(Btn("Выгрузить из VRAM",UnloadModel)); actions.Controls.Add(Btn("Удалить модель",DeleteModel)); actions.Controls.Add(Btn("Чат с моделью",OpenChat)); actions.Controls.Add(Btn("Конфиг OpenCode",CopyOpenCodeConfig)); actions.Controls.Add(Btn("OpenCode",LaunchOpenCode)); Row(right,11,"Действия",actions); root.Controls.Add(right,1,0);
        var group = new GroupBox { Text = "Журнал серверов", Dock = DockStyle.Fill, ForeColor = ForeColor, Padding = new Padding(8) }; group.Controls.Add(log); root.Controls.Add(group,0,1); root.SetColumnSpan(group,2); root.Controls.Add(status,0,2); root.SetColumnSpan(status,2);
        var menu = new MenuStrip { BackColor = Color.FromArgb(32,36,44), ForeColor = ForeColor }; var system = new ToolStripMenuItem("Система");
        system.DropDownItems.Add("Путь к ollama.exe…",null,(_,_)=>ChooseOllama()); system.DropDownItems.Add("Общий каталог моделей…",null,(_,_)=>ChooseModels()); system.DropDownItems.Add("Сохранить настройки",null,(_,_)=>SaveAll()); system.DropDownItems.Add("Мониторинг выбранного сервера",null,(_,_)=>OpenMonitor()); system.DropDownItems.Add("Проверить обновления",null,async (_,_)=>await UpdateManager.CheckAsync(this)); system.DropDownItems.Add("Откатить последнее обновление",null,async (_,_)=>await UpdateManager.RollbackAsync(this)); menu.Items.Add(system); MainMenuStrip=menu; Controls.Add(menu);
        foreach(var p in settings.Servers) servers.Items.Add(p); servers.DisplayMember=nameof(ServerProfile.Name); servers.SelectedIndexChanged+=(_,_)=>ShowProfile(); manager.Log+=WriteLog;
        Shown+=async (_,_)=>{if(servers.Items.Count>0)servers.SelectedIndex=0;foreach(var p in settings.Servers.Where(x=>x.AutoStart))try{await manager.StartAsync(p,settings);}catch(Exception ex){WriteLog(ex.Message);}};
        FormClosing+=(_,_)=>{SaveAll();manager.Dispose();}; Style(this);
    }

    private static TextBox Field()=>new(){Dock=DockStyle.Fill};
    private static void Row(TableLayoutPanel t,int r,string label,Control c){t.RowStyles.Add(new RowStyle(SizeType.Absolute,38));t.Controls.Add(new Label{Text=label,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft},0,r);c.Dock=DockStyle.Fill;t.Controls.Add(c,1,r);}
    private Button Btn(string text,Action action){var b=new Button{Text=text,AutoSize=true,Height=31,FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(54,61,73),ForeColor=ForeColor,Margin=new Padding(3)};b.FlatAppearance.BorderColor=Color.FromArgb(83,94,112);b.Click+=(_,_)=>{try{action();}catch(Exception ex){WriteLog(ex.Message);}};return b;}
    private void Style(Control parent){foreach(Control c in parent.Controls){if(c is TextBox or ComboBox or ListBox){c.BackColor=Color.FromArgb(35,40,49);c.ForeColor=ForeColor;}else if(c is not Button){c.BackColor=c is GroupBox?Color.FromArgb(30,34,42):BackColor;c.ForeColor=ForeColor;}Style(c);}}
    private ServerProfile? Selected=>servers.SelectedItem as ServerProfile;
    private void ShowProfile(){var p=Selected;if(p is null)return;loading=true;name.Text=p.Name;host.Text=p.Host;backend.SelectedItem=p.Backend switch { GpuBackend.Cuda => "CUDA", GpuBackend.Cpu => "CPU", _ => "Vulkan" };device.Text=p.DeviceId;model.Text=p.Model;context.Text=p.ContextLength;keep.Text=p.KeepAlive;parallel.Text=p.ParallelRequests;kv.SelectedItem=p.KvCacheType;if(kv.SelectedIndex<0)kv.SelectedIndex=0;flash.Checked=p.FlashAttention;autoStart.Checked=p.AutoStart;status.Text="Профиль: "+p.Name;loading=false;}
    private void SaveProfile(){var p=Selected;if(p is null||loading)return;p.Name=name.Text.Trim();p.Host=host.Text.Trim();p.Backend=Enum.TryParse<GpuBackend>(backend.SelectedItem?.ToString(), true, out var b)?b:GpuBackend.Vulkan;p.DeviceId=device.Text.Trim();p.Model=model.Text.Trim();p.ContextLength=context.Text.Trim();p.KeepAlive=keep.Text.Trim();p.ParallelRequests=parallel.Text.Trim();p.KvCacheType=kv.SelectedItem?.ToString()??"f16";p.FlashAttention=flash.Checked;p.AutoStart=autoStart.Checked;settings.Save();servers.Refresh();status.Text="Профиль сохранён";}
    private void SaveAll(){SaveProfile();settings.Save();}
    private void AddProfile()
    {
        var used = settings.Servers.Select(x => x.Host.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var port = 11435;
        while (used.Contains("127.0.0.1:" + port)) port++;
        var profile = new ServerProfile { Name = "Новый сервер", Host = "127.0.0.1:" + port };
        settings.Servers.Add(profile);
        servers.Items.Add(profile);
        servers.SelectedItem = profile;
        SaveProfile();
    }
    private async void RemoveProfile()
    {
        var profile = Selected;
        if (profile is null) return;
        if (MessageBox.Show("Удалить профиль " + profile.Name + "?", "Подтверждение",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        try { await manager.StopAsync(profile); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Не удалось остановить сервер: " + ex.Message, "Удаление профиля",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        settings.Servers.Remove(profile);
        servers.Items.Remove(profile);
        settings.Save();
    }
    private async void StartServer(){var p=Selected;if(p is null)return;SaveProfile();try{await manager.StartAsync(p,settings);status.Text="Сервер запущен";}catch(Exception ex){WriteLog(ex.ToString());MessageBox.Show(this,ex.Message,"Запуск Ollama",MessageBoxButtons.OK,MessageBoxIcon.Warning);}}
    private async void StopServer()
    {
        var profile = Selected;
        if (profile is null) return;
        try
        {
            await manager.StopAsync(profile);
            status.Text = "Сервер остановлен";
        }
        catch (Exception ex)
        {
            WriteLog("Ошибка остановки: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Остановка Ollama", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
    private async void RefreshModels()
    {
        var profile = Selected;
        if (profile is null) return;
        try
        {
            if (!manager.IsManagedRunning(profile)) await manager.StartAsync(profile, settings);
            var list = await manager.GetModelsAsync(profile);
            if (list.Count == 0)
            {
                WriteLog("На сервере нет установленных моделей.");
                return;
            }

            var menu = new ContextMenuStrip();
            menu.Closed += (_, _) => menu.Dispose();
            foreach (var item in list)
            {
                menu.Items.Add(item, null, (_, _) =>
                {
                    model.Text = item;
                    profile.Model = item;
                    SaveProfile();
                });
            }
            menu.Show(Cursor.Position);
            WriteLog(profile.Name + ": найдено моделей " + list.Count);
        }
        catch (Exception ex) { WriteLog("Список моделей: " + ex.Message); }
    }
    private async void PullModel()
    {
        var p = Selected;
        if (p is null) return;
        SaveProfile();
        var modelName = model.Text.Trim();
        if (string.IsNullOrWhiteSpace(modelName))
        {
            MessageBox.Show(this, "Введите имя модели, например qwen3:8b.", "Загрузка модели");
            return;
        }
        try
        {
            if (!manager.IsManagedRunning(p)) await manager.StartAsync(p, settings);
            status.Text = "Загрузка модели: " + modelName;
            await manager.PullModelAsync(p, modelName, WriteLog);
            p.Model = modelName;
            SaveProfile();
            status.Text = "Модель загружена: " + modelName;
        }
        catch (Exception ex)
        {
            WriteLog("Ошибка загрузки модели: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Загрузка модели", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async void DeleteModel()
    {
        var p = Selected;
        if (p is null || string.IsNullOrWhiteSpace(model.Text)) return;
        var modelName = model.Text.Trim();
        if (MessageBox.Show(this, "Удалить модель " + modelName + " из общего хранилища Ollama?",
            "Подтверждение удаления", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        try
        {
            if (!manager.IsManagedRunning(p)) await manager.StartAsync(p, settings);

            // Model files are shared by all profiles. Unload the same model
            // from every managed server before deleting it from the common store.
            foreach (var other in settings.Servers.Where(x =>
                string.Equals(x.Model, modelName, StringComparison.OrdinalIgnoreCase)))
            {
                if (manager.IsManagedRunning(other))
                    await manager.UnloadModelAsync(other);
                other.Model = "";
            }

            await manager.UnloadModelAsync(p);
            await manager.DeleteModelAsync(p, modelName);
            model.Text = "";
            SaveProfile();
            settings.Save();
            WriteLog(p.Name + ": модель удалена из общего хранилища — " + modelName);
        }
        catch (Exception ex)
        {
            WriteLog("Ошибка удаления модели: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Удаление модели", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async void OpenChat()
    {
        var p = Selected;
        if (p is null || string.IsNullOrWhiteSpace(p.Model))
        {
            MessageBox.Show(this, "Назначьте модель выбранному серверу.", "Чат с моделью");
            return;
        }
        try
        {
            if (!manager.IsManagedRunning(p)) await manager.StartAsync(p, settings);
            using var chat = new ModelChatForm(manager, p);
            chat.ShowDialog(this);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Чат с моделью", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async void LoadModel(){var p=Selected;if(p is null)return;SaveProfile();try{if(!manager.IsManagedRunning(p))await manager.StartAsync(p,settings);await manager.LoadModelAsync(p);WriteLog(p.Name+": команда загрузки отправлена для "+p.Model);}catch(Exception ex){WriteLog(ex.Message);}}
    private async void UnloadModel()
    {
        var p = Selected;
        if (p is null) return;
        try
        {
            if (!manager.IsManagedRunning(p)) await manager.StartAsync(p, settings);
            await manager.UnloadModelAsync(p);
            WriteLog(p.Name + ": команда выгрузки отправлена.");
        }
        catch (Exception ex) { WriteLog(ex.Message); }
    }
    private void DiscoverGpu(){var found=GpuDiscovery.Discover();if(found.Count==0){MessageBox.Show(this,"Не удалось обнаружить устройства. Проверьте наличие nvidia-smi и vulkaninfo в PATH.","GPU");return;}using var dlg=new Form{Text="Выбор видеокарты",Width=620,Height=300,StartPosition=FormStartPosition.CenterParent};var list=new ListBox{Dock=DockStyle.Fill};foreach(var gpu in found)list.Items.Add(gpu);var ok=new Button{Text="Выбрать",Dock=DockStyle.Bottom,Height=36};dlg.Controls.Add(list);dlg.Controls.Add(ok);ok.Click+=(_,_)=>{if(list.SelectedItem is GpuDevice gpu){backend.SelectedItem=gpu.Backend;device.Text=gpu.Id;dlg.DialogResult=DialogResult.OK;dlg.Close();}};if(dlg.ShowDialog(this)==DialogResult.OK)WriteLog("Выбрано устройство "+list.SelectedItem);}
    private void ChooseOllama(){using var d=new OpenFileDialog{Filter="Ollama executable|ollama.exe|All files|*.*"};if(d.ShowDialog(this)==DialogResult.OK){settings.OllamaExecutable=d.FileName;settings.Save();}}
    private void ChooseModels(){using var d=new FolderBrowserDialog{Description="Каталог моделей Ollama"};if(d.ShowDialog(this)==DialogResult.OK){settings.ModelsDirectory=d.SelectedPath;settings.Save();}}

    private void CopyOpenCodeConfig()
    {
        var configured = settings.Servers
            .Where(p => !string.IsNullOrWhiteSpace(p.Model) && !string.IsNullOrWhiteSpace(p.Host))
            .ToList();
        if (configured.Count == 0)
        {
            MessageBox.Show(this, "Сначала назначьте модели хотя бы одному профилю.", "OpenCode");
            return;
        }

        var providers = new Dictionary<string, object>();
        foreach (var profile in configured)
        {
            var suffix = new string(profile.Id.Where(char.IsLetterOrDigit).Take(12).ToArray());
            var key = "ollama_" + (string.IsNullOrWhiteSpace(suffix) ? Guid.NewGuid().ToString("N")[..12] : suffix);
            var endpoint = profile.Host.Contains("://", StringComparison.Ordinal)
                ? profile.Host.TrimEnd('/')
                : "http://" + profile.Host.Trim().TrimEnd('/');

            providers[key] = new Dictionary<string, object>
            {
                ["npm"] = "@ai-sdk/openai-compatible",
                ["name"] = profile.Name,
                ["options"] = new Dictionary<string, object> { ["baseURL"] = endpoint + "/v1" },
                ["models"] = new Dictionary<string, object>
                {
                    [profile.Model] = new Dictionary<string, object> { ["name"] = profile.Model }
                }
            };
        }

        var json = System.Text.Json.JsonSerializer.Serialize(
            new Dictionary<string, object> { ["provider"] = providers },
            new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        Clipboard.SetText(json);
        MessageBox.Show(this,
            "Конфигурация всех профилей скопирована. Объедините объект provider с существующим opencode.json; остальные настройки OpenCode не изменяются.",
            "OpenCode");
    }

    private void OpenMonitor(){var p=Selected;if(p is null)return;using var form=new MonitorForm(p);form.ShowDialog(this);}
    private void LaunchOpenCode(){Process.Start(new ProcessStartInfo(settings.OpenCodeCommand){UseShellExecute=true});}
    private void WriteLog(string text){if(IsDisposed)return;if(InvokeRequired){BeginInvoke(()=>WriteLog(text));return;}log.AppendText("["+DateTime.Now.ToString("HH:mm:ss")+"] "+text+Environment.NewLine);log.SelectionStart=log.TextLength;log.ScrollToCaret();}
}