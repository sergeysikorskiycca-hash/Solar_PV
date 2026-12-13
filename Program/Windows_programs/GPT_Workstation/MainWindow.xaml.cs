using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using GPTWorkstation.Models;
using GPTWorkstation.Services;

namespace GPTWorkstation;

public partial class MainWindow : Window
{
    public ObservableCollection<ChatMessage> Messages { get; } = new();
    private readonly ObservableCollection<string> _activities = new();
    private readonly UserSettings _settings;
    private CodexAppServerClient? _client;
    private string? _codexExecutable;
    private string? _threadId;
    private string? _activeTurnId;
    private string? _terminalProcessId;
    private string _latestDiff = "";
    private ChatMessage? _currentAssistantMessage;
    private bool _loadingHistory;
    private bool _allowClose;
    private string _accountSummary = "Ожидание авторизации";

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
        ActivityList.ItemsSource = _activities;
        _settings = LoadSettings();
        AutonomousCheck.IsChecked = _settings.AutonomousMode;
        if (!string.IsNullOrWhiteSpace(_settings.WorkspacePath) &&
            Directory.Exists(_settings.WorkspacePath))
            SetWorkspace(_settings.WorkspacePath);

        if (AppPaths.IsFallbackStorage)
            DataLocationText.Text = "Данные: " + AppPaths.DataRoot + " (резервное хранилище)";
        else
            DataLocationText.Text = "Данные рядом с программой";

        Messages.Add(new ChatMessage("system",
            "Добро пожаловать в GPT Workstation. Выбери папку проекта, подключи Codex через аккаунт ChatGPT и поручай GPT работу с файлами, командами и сборками."));
        Loaded += MainWindow_Loaded;
        AutonomousCheck.Checked += (_, _) => AutonomousModeChanged();
        AutonomousCheck.Unchecked += (_, _) => AutonomousModeChanged();
        UpdatePermissionDescription();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _codexExecutable = CodexInstaller.FindExecutable();
        if (_codexExecutable is null)
        {
            RuntimeStatusText.Text = "Встроенный Codex Runtime отсутствует или повреждён. Переустанови GPT Workstation.";
            AddActivity("Codex Runtime не найден. Установщик должен содержать полный пакет движка.");
            InstallButton.Content = "Повторить проверку Runtime";
            InstallButton.IsEnabled = true;
            ConnectButton.IsEnabled = false;
            HeaderLoginButton.IsEnabled = false;
            return;
        }

        InstallButton.Visibility = Visibility.Collapsed;
        RuntimeStatusText.Text = CodexInstaller.IsBundledRuntime
            ? "Встроенный Codex Runtime готов: " + Path.GetFileName(_codexExecutable)
            : "Найден внешний Codex Runtime: " + Path.GetFileName(_codexExecutable);
        HeaderLoginButton.IsEnabled = true;
        await StartServerAndCheckAccountAsync();
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose && _client is not null)
        {
            e.Cancel = true;
            SaveSettings();
            await CloseTerminalAsync();
            await _client.DisposeAsync();
            _client = null;
            _allowClose = true;
            Close();
            return;
        }

        SaveSettings();
        base.OnClosing(e);
    }

    private async Task<bool> EnsureServerAsync()
    {
        if (_client?.IsRunning == true) return true;

        _codexExecutable ??= CodexInstaller.FindExecutable();
        if (_codexExecutable is null)
        {
            RuntimeStatusText.Text = "Codex Runtime не установлен.";
            return false;
        }

        string workspace = GetWorkspaceOrDefault();
        CodexInstaller.EnsureConfiguration();
        var client = new CodexAppServerClient();
        client.NotificationReceived += Client_NotificationReceived;
        client.ServerRequestReceived += Client_ServerRequestReceived;
        client.StandardErrorReceived += Client_StandardErrorReceived;

        try
        {
            SetStatus("Запуск Codex App Server…");
            await client.StartAsync(_codexExecutable, AppPaths.CodexHome, workspace);
            _client = client;
            RuntimeStatusText.Text = "Codex App Server работает";
            AddActivity("Codex App Server запущен.");
            return true;
        }
        catch
        {
            await client.DisposeAsync();
            throw;
        }
    }

    private async Task StartServerAndCheckAccountAsync()
    {
        try
        {
            if (!await EnsureServerAsync()) return;
            await CheckAccountAsync();
        }
        catch (Exception ex)
        {
            AppPaths.Log("Не удалось подключиться к Codex App Server", ex);
            RuntimeStatusText.Text = "Ошибка запуска Codex";
            SetStatus(ex.Message);
            AddActivity("Ошибка подключения: " + ex.Message);
        }
    }

    private async Task CheckAccountAsync()
    {
        if (_client is null) return;
        JsonNode? response = await _client.RequestAsync("account/read",
            new JsonObject { ["refreshToken"] = false });
        JsonNode? account = response?["account"];
        bool authenticated = account is not null;
        if (!authenticated)
        {
            HeaderAccountText.Text = "Не авторизовано";
            _accountSummary = "Войди через свой аккаунт ChatGPT. API-ключ не требуется.";
            AccountDetailsText.Text = _accountSummary;
            LoginButton.IsEnabled = true;
            HeaderLoginButton.IsEnabled = true;
            LoginButton.Content = "Войти через ChatGPT";
            return;
        }

        string authType = account?["type"]?.ToString() ?? "подключено";
        string plan = account?["planType"]?.ToString() ?? "план не указан";
        string email = account?["email"]?.ToString() ?? "";
        HeaderAccountText.Text = "ChatGPT: " + plan;
        _accountSummary = $"{authType} · {plan}" +
                          (string.IsNullOrWhiteSpace(email) ? "" : Environment.NewLine + email);
        AccountDetailsText.Text = _accountSummary;
        LoginButton.IsEnabled = false;
        HeaderLoginButton.IsEnabled = false;
        await LoadModelsAsync();
        await LoadHistoryAsync();
        await UpdateRateLimitsAsync();
        await LoadMcpServersAsync();
    }


    private async Task UpdateRateLimitsAsync()
    {
        if (_client?.IsRunning != true) return;
        try
        {
            JsonNode? response = await _client.RequestAsync("account/rateLimits/read", new JsonObject());
            JsonNode? primary = response?["rateLimits"]?["primary"];
            if (primary is null) return;

            double used = 0;
            double.TryParse(primary["usedPercent"]?.ToString(),
                System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out used);
            string window = primary["windowDurationMins"]?.ToString() ?? "?";
            string reset = "";
            if (long.TryParse(primary["resetsAt"]?.ToString(), out long timestamp))
            {
                try
                {
                    reset = " · сброс " +
                        DateTimeOffset.FromUnixTimeSeconds(timestamp).ToLocalTime().ToString("HH:mm");
                }
                catch (ArgumentOutOfRangeException) { }
            }

            AccountDetailsText.Text = _accountSummary +
                Environment.NewLine +
                $"Лимит Codex: использовано {used:0.#}% · окно {window} мин{reset}.";
        }
        catch (Exception ex)
        {
            AppPaths.Log("Не удалось получить сведения о лимитах Codex", ex);
        }
    }

    private async Task LoadModelsAsync()
    {
        if (_client is null) return;
        try
        {
            JsonNode? response = await _client.RequestAsync("model/list",
                new JsonObject { ["limit"] = 100, ["includeHidden"] = false });
            var models = new List<ModelOption>();
            if (response?["data"] is JsonArray data)
            {
                foreach (JsonNode? entry in data)
                {
                    if (entry is null) continue;
                    string id = entry["id"]?.ToString() ?? entry["model"]?.ToString() ?? "";
                    if (string.IsNullOrWhiteSpace(id)) continue;

                    var efforts = new List<string>();
                    if (entry["supportedReasoningEfforts"] is JsonArray effortArray)
                    {
                        foreach (JsonNode? effort in effortArray)
                        {
                            string? value = effort?["reasoningEffort"]?.ToString();
                            if (!string.IsNullOrWhiteSpace(value)) efforts.Add(value);
                        }
                    }

                    models.Add(new ModelOption
                    {
                        Id = id,
                        Name = entry["displayName"]?.ToString() ?? id,
                        DefaultEffort = entry["defaultReasoningEffort"]?.ToString() ?? "medium",
                        Efforts = efforts,
                        IsDefault = entry["isDefault"]?.GetValue<bool>() ?? false
                    });
                }
            }

            ModelCombo.ItemsSource = models;
            ModelOption? selected = models.FirstOrDefault(m => m.Id == _settings.ModelId)
                                    ?? models.FirstOrDefault(m => m.IsDefault)
                                    ?? models.FirstOrDefault();
            if (selected is not null)
            {
                ModelCombo.SelectedItem = selected;
                UpdateEffortOptions(selected);
            }

            AddActivity($"Получен список моделей: {models.Count}.");
            if (models.Count == 0)
                SetStatus("Codex подключён, но доступные модели не получены.");
            else
                SetStatus($"Codex готов. Доступно моделей: {models.Count}.");
        }
        catch (Exception ex)
        {
            AppPaths.Log("Не удалось получить список моделей", ex);
            AddActivity("Ошибка списка моделей: " + ex.Message);
        }
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (await EnsureServerAsync())
                await CheckAccountAsync();
        }
        catch (Exception ex)
        {
            ShowError("Не удалось подключить Codex", ex);
        }
    }

    private async void Login_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!await EnsureServerAsync() || _client is null) return;
            JsonNode? response = await _client.RequestAsync("account/login/start",
                new JsonObject
                {
                    ["type"] = "chatgpt",
                    ["useHostedLoginSuccessPage"] = true,
                    ["appBrand"] = "chatgpt"
                });

            string? authUrl = response?["authUrl"]?.ToString();
            if (string.IsNullOrWhiteSpace(authUrl))
                throw new InvalidOperationException("Codex не вернул адрес авторизации.");

            Process.Start(new ProcessStartInfo(authUrl) { UseShellExecute = true });
            LoginButton.IsEnabled = false;
            HeaderLoginButton.IsEnabled = false;
            AccountDetailsText.Text = "Заверши вход в открывшемся браузере. Приложение дождётся подтверждения.";
            SetStatus("Ожидание входа через ChatGPT…");
            AddActivity("Открыта официальная авторизация ChatGPT.");
        }
        catch (Exception ex)
        {
            ShowError("Не удалось начать вход через ChatGPT", ex);
        }
    }

    private async void InstallCodex_Click(object sender, RoutedEventArgs e)
    {
        InstallButton.IsEnabled = false;
        _codexExecutable = CodexInstaller.FindExecutable();
        if (_codexExecutable is null)
        {
            RuntimeStatusText.Text = "Полный Codex Runtime не найден. Установи GPT Workstation заново из полного установщика.";
            MessageBox.Show(this,
                "Встроенный Codex Runtime отсутствует. Отдельная загрузка движка при запуске отключена.\n\nПереустанови GPT Workstation из полного установщика.",
                "Codex Runtime", MessageBoxButton.OK, MessageBoxImage.Error);
            InstallButton.IsEnabled = true;
            return;
        }

        InstallButton.Visibility = Visibility.Collapsed;
        RuntimeStatusText.Text = "Codex Runtime найден.";
        ConnectButton.IsEnabled = true;
        HeaderLoginButton.IsEnabled = true;
        await StartServerAndCheckAccountAsync();
    }


    private void OpenCodexConfig_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            CodexInstaller.EnsureConfiguration();
            string path = Path.Combine(AppPaths.CodexHome, "config.toml");
            var editor = new ProcessStartInfo("notepad.exe") { UseShellExecute = false };
            editor.ArgumentList.Add(path);
            Process.Start(editor);
            AddActivity("Открыта конфигурация Codex. После изменения нажми «Перезагрузить MCP»; для новых OAuth-разрешений может потребоваться перезапуск Codex.");
        }
        catch (Exception ex)
        {
            ShowError("Не удалось открыть конфигурацию Codex", ex);
        }
    }


    private async void RestartCodex_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SaveSettings();
            await CloseTerminalAsync();
            if (_client is not null)
            {
                await _client.DisposeAsync();
                _client = null;
            }
            _activeTurnId = null;
            _threadId = null;
            StopButton.IsEnabled = false;
            AddActivity("Перезапуск Codex App Server…");
            await StartServerAndCheckAccountAsync();
        }
        catch (Exception ex)
        {
            ShowError("Не удалось перезапустить Codex", ex);
        }
    }


    private async Task LoadMcpServersAsync()
    {
        if (_client?.IsRunning != true) return;
        try
        {
            var parameters = new JsonObject
            {
                ["detail"] = "toolsAndAuthOnly",
                ["limit"] = 100
            };
            if (!string.IsNullOrWhiteSpace(_threadId))
                parameters["threadId"] = _threadId;

            JsonNode? response = await _client.RequestAsync("mcpServerStatus/list", parameters);
            string? selected = (McpServerCombo.SelectedItem as McpServerOption)?.Name;
            var servers = new List<McpServerOption>();
            if (response?["data"] is JsonArray serverData)
            {
                foreach (JsonNode? item in serverData)
                {
                    string? name = item?["name"]?.ToString();
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    servers.Add(new McpServerOption
                    {
                        Name = name,
                        AuthStatus = item?["authStatus"]?.ToString() ?? "unknown",
                        RuntimeStatus = item?["runtimeStatus"]?.ToString() ?? "unknown"
                    });
                }
            }
            McpServerCombo.ItemsSource = servers;
            McpServerCombo.SelectedItem = servers.FirstOrDefault(x => x.Name == selected)
                                          ?? servers.FirstOrDefault();
            AddActivity($"MCP: найдено серверов — {servers.Count}.");
        }
        catch (Exception ex)
        {
            AppPaths.Log("Не удалось получить список MCP-серверов", ex);
            AddActivity("Список MCP недоступен: " + ex.Message);
        }
    }

    private async void ReloadMcp_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!await EnsureServerAsync()) return;
            await _client!.RequestAsync("config/mcpServer/reload", new JsonObject());
            await LoadMcpServersAsync();
            AddActivity("Конфигурация MCP перезагружена.");
        }
        catch (Exception ex)
        {
            ShowError("Не удалось перезагрузить MCP", ex);
        }
    }

    private async void LoginMcp_Click(object sender, RoutedEventArgs e)
    {
        if (McpServerCombo.SelectedItem is not McpServerOption server)
        {
            MessageBox.Show(this, "Сначала выбери MCP-сервер. Если список пуст, добавь его в конфигурацию Codex и нажми «Перезагрузить MCP».",
                "MCP", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            if (!await EnsureServerAsync()) return;
            var parameters = new JsonObject { ["name"] = server.Name };
            if (!string.IsNullOrWhiteSpace(_threadId))
                parameters["threadId"] = _threadId;

            JsonNode? response = await _client!.RequestAsync("mcpServer/oauth/login", parameters);
            string? url = response?["authorizationUrl"]?.ToString();
            if (string.IsNullOrWhiteSpace(url) ||
                !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ||
                (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
                throw new InvalidOperationException("MCP-сервер не вернул безопасную HTTP(S) ссылку авторизации.");

            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            AddActivity("Открыта авторизация MCP-сервера: " + server.Name);
            SetStatus("Заверши авторизацию MCP в браузере.");
        }
        catch (Exception ex)
        {
            ShowError("Не удалось авторизовать MCP-сервер", ex);
        }
    }


    private async void LoadApps_Click(object sender, RoutedEventArgs e)
    {
        await LoadAppsAsync();
    }

    private async Task LoadAppsAsync()
    {
        if (!await EnsureServerAsync() || _client is null) return;
        try
        {
            var parameters = new JsonObject
            {
                ["limit"] = 100,
                ["forceRefetch"] = true
            };
            if (!string.IsNullOrWhiteSpace(_threadId))
                parameters["threadId"] = _threadId;

            JsonNode? available = await _client.RequestAsync("app/list", parameters);
            var appIds = new List<string>();
            var appOptions = new List<AppOption>();
            if (available?["data"] is JsonArray apps)
            {
                foreach (JsonNode? app in apps)
                {
                    if (app is null) continue;
                    string id = app["id"]?.ToString() ?? "";
                    string name = app["name"]?.ToString() ?? id;
                    if (string.IsNullOrWhiteSpace(id)) continue;
                    bool accessible = app["isAccessible"]?.GetValue<bool>() ?? false;
                    bool enabled = app["isEnabled"]?.GetValue<bool>() ?? false;
                    appIds.Add(id);
                    AddActivity($"Приложение ChatGPT: {name} · доступно: {accessible} · включено: {enabled}");
                    appOptions.Add(new AppOption
                    {
                        Id = id,
                        Name = name,
                        Description = app["description"]?.ToString() ?? "",
                        IsAccessible = accessible,
                        IsEnabled = enabled
                    });
                }
            }
            AppCombo.ItemsSource = appOptions.Where(x => x.IsAccessible && x.IsEnabled).ToList();
            AppCombo.SelectedItem = null;

            var installedParameters = new JsonObject { ["forceRefresh"] = true };
            if (!string.IsNullOrWhiteSpace(_threadId))
                installedParameters["threadId"] = _threadId;
            JsonNode? installed = await _client.RequestAsync("app/installed", installedParameters);
            if (installed?["apps"] is JsonArray installedApps)
            {
                foreach (JsonNode? app in installedApps)
                {
                    if (app is null) continue;
                    AddActivity($"Подключение {app["runtimeName"] ?? app["id"]}: включено {app["enabled"]}, доступно GPT {app["callable"]}.");
                }
            }

            if (appIds.Count == 0)
                AddActivity("Доступные приложения ChatGPT не найдены или не включены для этого аккаунта.");
        }
        catch (Exception ex)
        {
            AppPaths.Log("Не удалось получить список приложений ChatGPT", ex);
            AddActivity("Приложения ChatGPT недоступны: " + ex.Message);
        }
    }


    private void ShowDiff_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_latestDiff)) return;
        new DiffDialog(_latestDiff) { Owner = this }.ShowDialog();
    }

    private async void ReviewChanges_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!await EnsureServerAsync()) return;
            await InterruptActiveTurnIfNeededAsync();
            if (string.IsNullOrWhiteSpace(_threadId))
            {
                ModelOption? model = ModelCombo.SelectedItem as ModelOption;
                if (model is null)
                {
                    await CheckAccountAsync();
                    model = ModelCombo.SelectedItem as ModelOption;
                }
                if (model is null) return;
                await StartThreadAsync(model);
            }

            JsonNode? response = await _client!.RequestAsync("review/start", new JsonObject
            {
                ["threadId"] = _threadId,
                ["delivery"] = "inline",
                ["target"] = new JsonObject { ["type"] = "uncommittedChanges" }
            });
            _activeTurnId = response?["turn"]?["id"]?.ToString();
            StopButton.IsEnabled = !string.IsNullOrWhiteSpace(_activeTurnId);
            SetStatus("Codex выполняет независимую проверку изменений…");
            AddActivity("Запущен встроенный Codex Code Review.");
        }
        catch (Exception ex)
        {
            ShowError("Не удалось запустить проверку изменений", ex);
        }
    }


    private void OpenSkillsFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string path = Path.Combine(AppPaths.CodexHome, "skills");
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowError("Не удалось открыть папку skills", ex);
        }
    }

    private void OpenAgentsFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string path = Path.Combine(AppPaths.CodexHome, "agents");
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowError("Не удалось открыть папку помощников", ex);
        }
    }

    private void ChooseWorkspace_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Выбери рабочую папку проекта",
            Multiselect = false,
            InitialDirectory = Directory.Exists(_settings.WorkspacePath)
                ? _settings.WorkspacePath
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };

        if (dialog.ShowDialog(this) == true)
            SetWorkspace(dialog.FolderName);
    }

    private void SetWorkspace(string path)
    {
        if (!Directory.Exists(path)) return;
        if (!string.Equals(_settings.WorkspacePath, path, StringComparison.OrdinalIgnoreCase))
            _ = CloseTerminalAsync();
        _settings.WorkspacePath = Path.GetFullPath(path);
        WorkspacePathText.Text = _settings.WorkspacePath;
        WorkspaceTreeBuilder.Populate(WorkspaceTree, _settings.WorkspacePath);
        SaveSettings();
        AddActivity("Рабочая папка: " + _settings.WorkspacePath);
        SetStatus("Выбрана рабочая папка.");
    }

    private void RefreshWorkspace_Click(object sender, RoutedEventArgs e)
    {
        if (Directory.Exists(_settings.WorkspacePath))
            WorkspaceTreeBuilder.Populate(WorkspaceTree, _settings.WorkspacePath);
    }


    private async void RefreshHistory_Click(object sender, RoutedEventArgs e)
    {
        await LoadHistoryAsync();
    }

    private async void HistoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingHistory || HistoryList.SelectedItem is not ThreadOption option ||
            option.Id == _threadId) return;
        try
        {
            await ResumeThreadAsync(option);
        }
        catch (Exception ex)
        {
            ShowError("Не удалось открыть диалог", ex);
        }
    }

    private async Task LoadHistoryAsync()
    {
        if (_client?.IsRunning != true) return;
        try
        {
            JsonNode? response = await _client.RequestAsync("thread/list", new JsonObject
            {
                ["limit"] = 40,
                ["sortKey"] = "updated_at",
                ["sourceKinds"] = new JsonArray { JsonValue.Create("appServer") }
            });
            var items = new List<ThreadOption>();
            if (response?["data"] is JsonArray data)
            {
                foreach (JsonNode? item in data)
                {
                    if (item is null) continue;
                    string id = item["id"]?.ToString() ?? "";
                    if (string.IsNullOrWhiteSpace(id)) continue;
                    string preview = item["preview"]?.ToString() ?? "";
                    string title = item["name"]?.ToString() ?? preview;
                    if (string.IsNullOrWhiteSpace(title)) title = "Новый разговор";
                    long updated = 0;
                    long.TryParse(item["updatedAt"]?.ToString(), out updated);
                    items.Add(new ThreadOption
                    {
                        Id = id,
                        Title = title,
                        Preview = preview,
                        UpdatedAt = updated
                    });
                }
            }

            _loadingHistory = true;
            HistoryList.ItemsSource = items;
            HistoryList.SelectedItem = items.FirstOrDefault(x => x.Id == _threadId)
                                       ?? items.FirstOrDefault(x => x.Id == _settings.ThreadId);
            _loadingHistory = false;

            if (string.IsNullOrWhiteSpace(_threadId) &&
                !string.IsNullOrWhiteSpace(_settings.ThreadId))
            {
                ThreadOption? previous = items.FirstOrDefault(x => x.Id == _settings.ThreadId);
                if (previous is not null)
                    await ResumeThreadAsync(previous);
            }
        }
        catch (Exception ex)
        {
            _loadingHistory = false;
            AppPaths.Log("Не удалось загрузить историю диалогов", ex);
            AddActivity("История диалогов недоступна: " + ex.Message);
        }
    }

    private async Task ResumeThreadAsync(ThreadOption option)
    {
        if (_client is null) return;
        await InterruptActiveTurnIfNeededAsync();
        await _client.RequestAsync("thread/resume", new JsonObject
        {
            ["threadId"] = option.Id,
            ["excludeTurns"] = true
        });

        _threadId = option.Id;
        _activeTurnId = null;
        _currentAssistantMessage = null;
        _latestDiff = "";
        DiffButton.IsEnabled = false;
        Messages.Clear();
        ChatTitleText.Text = option.Title;

        JsonNode? history = await _client.RequestAsync("thread/turns/list", new JsonObject
        {
            ["threadId"] = option.Id,
            ["limit"] = 50,
            ["sortDirection"] = "desc",
            ["itemsView"] = "full"
        });

        if (history?["data"] is JsonArray turns)
        {
            foreach (JsonNode? turn in turns.Reverse())
            {
                if (turn?["items"] is not JsonArray items) continue;
                foreach (JsonNode? item in items)
                {
                    if (item is null) continue;
                    string type = item["type"]?.ToString() ?? "";
                    if (type == "userMessage")
                    {
                        string text = "";
                        if (item["content"] is JsonArray content)
                            text = string.Join(Environment.NewLine, content
                                .Where(x => x?["type"]?.ToString() == "text")
                                .Select(x => x?["text"]?.ToString() ?? ""));
                        if (!string.IsNullOrWhiteSpace(text))
                            Messages.Add(new ChatMessage("user", text));
                    }
                    else if (type == "agentMessage")
                    {
                        string text = item["text"]?.ToString() ?? "";
                        if (!string.IsNullOrWhiteSpace(text))
                            Messages.Add(new ChatMessage("assistant", text));
                    }
                }
            }
        }

        SaveSettings();
        SetStatus("Диалог восстановлен.");
        AddActivity("Восстановлен диалог: " + option.Title);
        ScrollChatToEnd();
    }

    private void WorkspaceTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is TreeViewItem item && item.Tag is string path)
            SetStatus(path);
    }

    private void WorkspaceTree_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (WorkspaceTree.SelectedItem is not TreeViewItem item || item.Tag is not string path)
            return;
        try
        {
            if (File.Exists(path))
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            else if (Directory.Exists(path))
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowError("Не удалось открыть выбранный объект", ex);
        }
    }

    private async void NewChat_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!await EnsureServerAsync()) return;
            await InterruptActiveTurnIfNeededAsync();
            ModelOption? model = ModelCombo.SelectedItem as ModelOption;
            if (model is null)
            {
                await CheckAccountAsync();
                model = ModelCombo.SelectedItem as ModelOption;
            }
            if (model is null) return;

            JsonNode? response = await _client!.RequestAsync("thread/start",
                new JsonObject
                {
                    ["model"] = model.Id,
                    ["cwd"] = GetWorkspaceOrDefault(),
                    ["serviceName"] = "gpt_workstation"
                });
            _threadId = response?["thread"]?["id"]?.ToString();
            if (string.IsNullOrWhiteSpace(_threadId))
                throw new InvalidOperationException("Codex не вернул идентификатор нового диалога.");

            Messages.Clear();
            _currentAssistantMessage = null;
            _latestDiff = "";
            DiffButton.IsEnabled = false;
            ChatTitleText.Text = "Новый разговор · " + model.Name;
            AddActivity("Создан новый диалог Codex: " + _threadId);
            await LoadHistoryAsync();
            await LoadMcpServersAsync();
            SetStatus("Новый диалог готов.");
            SaveSettings();
        }
        catch (Exception ex)
        {
            ShowError("Не удалось создать новый диалог", ex);
        }
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        string prompt = PromptBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(prompt)) return;

        try
        {
            if (!await EnsureServerAsync()) return;
            ModelOption? model = ModelCombo.SelectedItem as ModelOption;
            if (model is null)
            {
                await CheckAccountAsync();
                model = ModelCombo.SelectedItem as ModelOption;
            }
            if (model is null) return;
            if (string.IsNullOrWhiteSpace(_threadId))
                await StartThreadAsync(model);

            JsonArray userInput = BuildUserInput(prompt);
            AppCombo.SelectedItem = null;
            Messages.Add(new ChatMessage("user", prompt));
            PromptBox.Clear();
            _currentAssistantMessage = new ChatMessage("assistant", "");
            Messages.Add(_currentAssistantMessage);
            SendButton.IsEnabled = true;
            StopButton.IsEnabled = true;
            SetStatus("GPT выполняет задачу…");

            if (!string.IsNullOrWhiteSpace(_activeTurnId))
            {
                await _client!.RequestAsync("turn/steer", new JsonObject
                {
                    ["threadId"] = _threadId,
                    ["expectedTurnId"] = _activeTurnId,
                    ["input"] = new JsonArray
                    {
                        new JsonObject { ["type"] = "text", ["text"] = prompt }
                    }
                });
            }
            else
            {
                JsonObject sandboxPolicy = BuildSandboxPolicy();
                string approvalPolicy = AutonomousCheck.IsChecked == true ? "never" : "on-request";
                JsonObject parameters = new()
                {
                    ["threadId"] = _threadId,
                    ["input"] = userInput,
                    ["cwd"] = GetWorkspaceOrDefault(),
                    ["model"] = model.Id,
                    ["approvalPolicy"] = approvalPolicy,
                    ["sandboxPolicy"] = sandboxPolicy
                };
                if (EffortCombo.SelectedItem is string effort)
                    parameters["effort"] = effort;

                JsonNode? response = await _client!.RequestAsync("turn/start", parameters);
                _activeTurnId = response?["turn"]?["id"]?.ToString();
            }

            ScrollChatToEnd();
        }
        catch (Exception ex)
        {
            ShowError("Не удалось отправить задачу GPT", ex);
            StopButton.IsEnabled = false;
        }
    }

    private async Task StartThreadAsync(ModelOption model)
    {
        JsonNode? response = await _client!.RequestAsync("thread/start", new JsonObject
        {
            ["model"] = model.Id,
            ["cwd"] = GetWorkspaceOrDefault(),
            ["serviceName"] = "gpt_workstation"
        });
        _threadId = response?["thread"]?["id"]?.ToString();
        if (string.IsNullOrWhiteSpace(_threadId))
            throw new InvalidOperationException("Codex не вернул идентификатор диалога.");
        _latestDiff = "";
        DiffButton.IsEnabled = false;
        ChatTitleText.Text = "Разговор · " + model.Name;
        await LoadMcpServersAsync();
    }

    private JsonObject BuildSandboxPolicy()
    {
        if (AutonomousCheck.IsChecked == true)
            return new JsonObject { ["type"] = "dangerFullAccess" };

        return new JsonObject
        {
            ["type"] = "workspaceWrite",
            ["writableRoots"] = new JsonArray { GetWorkspaceOrDefault() },
            ["networkAccess"] = true
        };
    }


    private async Task InterruptActiveTurnIfNeededAsync()
    {
        if (_client is null || string.IsNullOrWhiteSpace(_threadId) ||
            string.IsNullOrWhiteSpace(_activeTurnId)) return;

        string threadId = _threadId;
        string turnId = _activeTurnId;
        await _client.RequestAsync("turn/interrupt", new JsonObject
        {
            ["threadId"] = threadId,
            ["turnId"] = turnId
        });
        _activeTurnId = null;
        StopButton.IsEnabled = false;
        AddActivity("Предыдущая задача остановлена перед переключением диалога.");
    }


    private JsonArray BuildUserInput(string prompt)
    {
        var input = new JsonArray();
        if (AppCombo.SelectedItem is AppOption app && app.IsAccessible && app.IsEnabled)
        {
            input.Add(new JsonObject
            {
                ["type"] = "text",
                ["text"] = "$" + app.Id + " " + prompt
            });
            input.Add(new JsonObject
            {
                ["type"] = "mention",
                ["name"] = app.Name,
                ["path"] = "app://" + app.Id
            });
        }
        else
        {
            input.Add(new JsonObject { ["type"] = "text", ["text"] = prompt });
        }
        return input;
    }

    private async void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (_client is null || string.IsNullOrWhiteSpace(_threadId) ||
            string.IsNullOrWhiteSpace(_activeTurnId)) return;
        try
        {
            await _client.RequestAsync("turn/interrupt", new JsonObject
            {
                ["threadId"] = _threadId,
                ["turnId"] = _activeTurnId
            });
            SetStatus("Запрошена остановка задачи.");
        }
        catch (Exception ex)
        {
            ShowError("Не удалось остановить задачу", ex);
        }
    }


    private async void RunTerminalCommand_Click(object sender, RoutedEventArgs e)
    {
        string commandText = TerminalCommandBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(commandText)) return;

        try
        {
            if (!await EnsureServerAsync()) return;
            if (AutonomousCheck.IsChecked != true)
            {
                await RunOneShotTerminalCommandAsync(commandText);
                return;
            }
            if (string.IsNullOrWhiteSpace(_terminalProcessId))
            {
                string processId = "gpt-workstation-terminal-" + Guid.NewGuid().ToString("N");
                _terminalProcessId = processId;
                Task<JsonNode?> terminalResponse = await _client!.BeginRequestAsync("command/exec",
                    new JsonObject
                    {
                        ["processId"] = processId,
                        ["command"] = new JsonArray
                        {
                            JsonValue.Create("powershell.exe"),
                            JsonValue.Create("-NoLogo"),
                            JsonValue.Create("-NoExit")
                        },
                        ["cwd"] = GetWorkspaceOrDefault(),
                        ["sandboxPolicy"] = BuildSandboxPolicy(),
                        ["tty"] = true,
                        ["streamStdoutStderr"] = true,
                        ["timeoutMs"] = 43200000
                    }, timeout: TimeSpan.FromHours(12));

                _ = ObserveTerminalSessionAsync(terminalResponse, processId);
                TerminalOutputBox.Clear();
                AddActivity("Запущен интерактивный PowerShell в рабочей папке.");
            }

            string payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(commandText + Environment.NewLine));
            await _client!.RequestAsync("command/exec/write", new JsonObject
            {
                ["processId"] = _terminalProcessId,
                ["deltaBase64"] = payload
            }, timeout: TimeSpan.FromSeconds(30));

            TerminalCommandBox.Clear();
        }
        catch (Exception ex)
        {
            _terminalProcessId = null;
            ShowError("Ошибка терминала PowerShell", ex);
        }
    }


    private async Task RunOneShotTerminalCommandAsync(string commandText)
    {
        AddActivity("> " + commandText);
        var command = new JsonArray
        {
            JsonValue.Create("powershell.exe"),
            JsonValue.Create("-NoLogo"),
            JsonValue.Create("-NoProfile"),
            JsonValue.Create("-Command"),
            JsonValue.Create(commandText)
        };
        JsonNode? response = await _client!.RequestAsync("command/exec", new JsonObject
        {
            ["command"] = command,
            ["cwd"] = GetWorkspaceOrDefault(),
            ["sandboxPolicy"] = BuildSandboxPolicy(),
            ["timeoutMs"] = 600000
        }, timeout: TimeSpan.FromMinutes(12));

        string stdout = response?["stdout"]?.ToString() ?? "";
        string stderr = response?["stderr"]?.ToString() ?? "";
        if (!string.IsNullOrWhiteSpace(stdout)) AppendTerminalOutput(stdout + Environment.NewLine);
        if (!string.IsNullOrWhiteSpace(stderr)) AppendTerminalOutput(stderr + Environment.NewLine);
        AddActivity("Команда завершена. Код: " + (response?["exitCode"]?.ToString() ?? "?"));
        TerminalCommandBox.Clear();
    }

    private async Task ObserveTerminalSessionAsync(Task<JsonNode?> responseTask, string processId)
    {
        try
        {
            JsonNode? response = await responseTask;
            if (_terminalProcessId == processId)
                _terminalProcessId = null;
            AddActivity("Терминал PowerShell завершился. Код: " +
                        (response?["exitCode"]?.ToString() ?? "?"));
        }
        catch (Exception ex)
        {
            if (_terminalProcessId == processId)
                _terminalProcessId = null;
            AddActivity("Терминал PowerShell остановлен: " + ex.Message);
        }
    }

    private async void CloseTerminal_Click(object sender, RoutedEventArgs e)
    {
        await CloseTerminalAsync();
    }

    private async Task CloseTerminalAsync()
    {
        if (_client?.IsRunning != true || string.IsNullOrWhiteSpace(_terminalProcessId))
        {
            _terminalProcessId = null;
            return;
        }

        string processId = _terminalProcessId;
        _terminalProcessId = null;
        try
        {
            await _client.RequestAsync("command/exec/terminate",
                new JsonObject { ["processId"] = processId },
                timeout: TimeSpan.FromSeconds(15));
            AddActivity("Терминал PowerShell закрыт.");
        }
        catch (Exception ex)
        {
            AppPaths.Log("Не удалось закрыть терминал", ex);
            AddActivity("Терминал завершён или уже не отвечает: " + ex.Message);
        }
    }

    private void AppendTerminalOutput(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(() => AppendTerminalOutput(text));
            return;
        }

        TerminalOutputBox.AppendText(text);
        TerminalOutputBox.ScrollToEnd();
    }

    private void AutonomousModeChanged()
    {
        UpdatePermissionDescription();
        _ = CloseTerminalAsync();
    }


    private void TerminalCommandBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            RunTerminalCommand_Click(sender, e);
        }
    }

    private void PromptBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled = true;
            Send_Click(sender, e);
        }
    }

    private void ModelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ModelCombo.SelectedItem is not ModelOption model) return;
        UpdateEffortOptions(model);
        _settings.ModelId = model.Id;
        SaveSettings();
    }

    private void UpdateEffortOptions(ModelOption model)
    {
        var values = model.Efforts.Count > 0
            ? model.Efforts
            : new[] { model.DefaultEffort };
        EffortCombo.ItemsSource = values;
        EffortCombo.SelectedItem = values.Contains(model.DefaultEffort)
            ? model.DefaultEffort
            : values.FirstOrDefault();
    }

    private void Client_NotificationReceived(object? sender, AppServerNotificationEventArgs e)
    {
        Dispatcher.InvokeAsync(() => HandleNotification(e));
    }

    private void HandleNotification(AppServerNotificationEventArgs e)
    {
        JsonObject p = e.Parameters;
        switch (e.Method)
        {
            case "item/agentMessage/delta":
            {
                string delta = p["delta"]?.ToString() ?? "";
                if (delta.Length == 0) break;
                _currentAssistantMessage ??= AddAssistantMessage();
                _currentAssistantMessage.Text += delta;
                ScrollChatToEnd();
                break;
            }
            case "item/commandExecution/outputDelta":
            {
                string delta = p["delta"]?.ToString() ?? "";
                if (delta.Length > 0) AddActivity(delta.TrimEnd());
                break;
            }
            case "command/exec/outputDelta":
            {
                string encoded = p["deltaBase64"]?.ToString() ?? "";
                if (encoded.Length > 0)
                {
                    try { AppendTerminalOutput(Encoding.UTF8.GetString(Convert.FromBase64String(encoded))); }
                    catch (FormatException ex) { AppPaths.Log("Некорректный блок вывода терминала", ex); }
                }
                break;
            }
            case "item/started":
            {
                JsonObject? item = p["item"] as JsonObject;
                if (item is not null) DescribeItem(item, "Начато");
                break;
            }
            case "item/completed":
            {
                JsonObject? item = p["item"] as JsonObject;
                if (item is not null)
                {
                    DescribeItem(item, "Завершено");
                    if (item["type"]?.ToString() == "exitedReviewMode" &&
                        !string.IsNullOrWhiteSpace(item["review"]?.ToString()))
                    {
                        Messages.Add(new ChatMessage("assistant",
                            "Результат проверки изменений:\n\n" + item["review"]!.ToString()));
                        ScrollChatToEnd();
                    }
                    if (item["type"]?.ToString() == "agentMessage" &&
                        string.IsNullOrWhiteSpace(_currentAssistantMessage?.Text))
                    {
                        _currentAssistantMessage ??= AddAssistantMessage();
                        _currentAssistantMessage.Text = item["text"]?.ToString() ?? "";
                    }
                }
                break;
            }
            case "turn/diff/updated":
                _latestDiff = p["diff"]?.ToString() ?? "";
                DiffButton.IsEnabled = !string.IsNullOrWhiteSpace(_latestDiff);
                if (Directory.Exists(_settings.WorkspacePath))
                    WorkspaceTreeBuilder.Populate(WorkspaceTree, _settings.WorkspacePath);
                AddActivity("Получен diff изменений файлов.");
                break;
            case "item/plan/delta":
                if (!string.IsNullOrWhiteSpace(p["delta"]?.ToString()))
                    AddActivity("План GPT: " + p["delta"]!.ToString());
                break;
            case "model/verification":
                AddActivity("OpenAI требует дополнительную проверку аккаунта.");
                SetStatus("Требуется проверка аккаунта ChatGPT.");
                break;
            case "configWarning":
                AddActivity("Предупреждение конфигурации: " +
                    (p["summary"]?.ToString() ?? p["details"]?.ToString() ?? "см. журнал"));
                break;
            case "turn/started":
                TurnStatusText.Text = "Выполняется";
                StopButton.IsEnabled = true;
                break;
            case "turn/completed":
            {
                string state = p["turn"]?["status"]?.ToString() ?? "завершено";
                string error = p["turn"]?["error"]?["message"]?.ToString() ?? "";
                _activeTurnId = null;
                StopButton.IsEnabled = false;
                TurnStatusText.Text = state;
                SetStatus(state == "completed" ? "Задача выполнена." : "Задача завершилась: " + state);
                if (!string.IsNullOrWhiteSpace(error)) AddActivity("Ошибка: " + error);
                SaveSettings();
                _ = LoadHistoryAsync();
                break;
            }
            case "turn/plan/updated":
                if (p["plan"] is JsonArray plan)
                    foreach (JsonNode? step in plan)
                        if (step is not null)
                            AddActivity($"План: {step["step"]} — {step["status"]}");
                break;
            case "account/updated":
            {
                string? authMode = p["authMode"]?.ToString();
                string? accountPlanType = p["planType"]?.ToString();
                if (authMode == "chatgpt")
                {
                    HeaderAccountText.Text = "ChatGPT: " + (accountPlanType ?? "подключено");
                    _accountSummary = "Аккаунт ChatGPT подключён. Доступные модели загружаются…";
                    AccountDetailsText.Text = _accountSummary;
                    LoginButton.IsEnabled = false;
                    HeaderLoginButton.IsEnabled = false;
                    _ = LoadModelsAsync();
                    _ = LoadHistoryAsync();
                    _ = UpdateRateLimitsAsync();
                }
                else if (string.IsNullOrWhiteSpace(authMode))
                {
                    HeaderAccountText.Text = "Не авторизовано";
                    _accountSummary = "Войди через свой аккаунт ChatGPT. API-ключ не требуется.";
                    AccountDetailsText.Text = _accountSummary;
                    LoginButton.IsEnabled = true;
                    HeaderLoginButton.IsEnabled = true;
                }
                break;
            }
            case "account/login/completed":
                if (p["success"]?.GetValue<bool>() == true)
                    _ = CheckAccountAsync();
                else
                {
                    string reason = p["error"]?.ToString() ?? "Вход отменён.";
                    AddActivity("Авторизация не завершена: " + reason);
                    LoginButton.IsEnabled = true;
                    HeaderLoginButton.IsEnabled = true;
                }
                break;
            case "account/rateLimits/updated":
                _ = UpdateRateLimitsAsync();
                break;
            case "mcpServer/oauthLogin/completed":
            {
                string name = p["name"]?.ToString() ?? "MCP";
                bool success = p["success"]?.GetValue<bool>() ?? false;
                string error = p["error"]?.ToString() ?? "";
                AddActivity(success
                    ? $"Авторизация MCP завершена: {name}. Перезапусти Codex, чтобы применить новую сессию."
                    : $"Авторизация MCP не завершена: {name}. {error}");
                _ = LoadMcpServersAsync();
                break;
            }
            case "mcpServer/startupStatus/updated":
            {
                string name = p["name"]?.ToString() ?? "MCP";
                string state = p["status"]?.ToString() ?? "unknown";
                string failure = p["failureReason"]?.ToString() ?? "";
                AddActivity($"MCP {name}: {state}" +
                    (string.IsNullOrWhiteSpace(failure) ? "" : " · " + failure));
                break;
            }
            case "model/rerouted":
                AddActivity($"Модель перенаправлена: {p["fromModel"]} → {p["toModel"]}. Причина: {p["reason"]}");
                break;
            case "warning":
            case "error":
                AddActivity(p["message"]?.ToString() ?? p.ToJsonString());
                break;
        }
    }

    private void DescribeItem(JsonObject item, string state)
    {
        string type = item["type"]?.ToString() ?? "действие";
        string detail = type switch
        {
            "commandExecution" => item["command"]?.ToJsonString() ?? "команда",
            "fileChange" => item["changes"]?.ToJsonString() ?? "изменение файлов",
            "mcpToolCall" => $"{item["server"]}/{item["tool"]}",
            "collabToolCall" => $"{item["tool"]} · помощник {item["agentStatus"]}",
            "webSearch" => item["query"]?.ToString() ?? "поиск",
            "plan" => item["text"]?.ToString() ?? "план",
            "enteredReviewMode" => item["review"]?.ToString() ?? "проверка изменений",
            "exitedReviewMode" => item["review"]?.ToString() ?? "проверка завершена",
            _ => type
        };
        string status = item["status"]?.ToString() ?? state;
        AddActivity($"{state}: {detail} [{status}]");
    }

    private ChatMessage AddAssistantMessage()
    {
        var message = new ChatMessage("assistant", "");
        Messages.Add(message);
        return message;
    }

    private void Client_ServerRequestReceived(object? sender, AppServerRequestEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(async () => await HandleServerRequestAsync(e)));
    }

    private async Task HandleServerRequestAsync(AppServerRequestEventArgs e)
    {
        try
        {
            if (e.Method is "item/commandExecution/requestApproval" or "item/fileChange/requestApproval")
            {
                bool accept;
                if (AutonomousCheck.IsChecked == true)
                    accept = true;
                else
                {
                    string detail = e.Parameters["command"]?.ToString()
                                    ?? e.Parameters["reason"]?.ToString()
                                    ?? e.Parameters["grantRoot"]?.ToString()
                                    ?? "Codex запрашивает разрешение на действие.";
                    var result = MessageBox.Show(this,
                        "GPT запрашивает разрешение:\n\n" + detail + "\n\nРазрешить действие?",
                        "Запрос разрешения Codex", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    accept = result == MessageBoxResult.Yes;
                }

                await _client!.RespondToServerRequestAsync(e.Id, new JsonObject
                {
                    ["decision"] = accept ? "accept" : "decline"
                });
                AddActivity(accept ? "Разрешение выдано." : "Действие отклонено.");
                return;
            }


            if (e.Method is "item/tool/requestUserInput" or "tool/requestUserInput")
            {
                var answers = new JsonObject();
                if (e.Parameters["questions"] is JsonArray questions)
                {
                    foreach (JsonNode? question in questions)
                    {
                        if (question is null) continue;
                        string id = question["id"]?.ToString() ?? Guid.NewGuid().ToString("N");
                        string header = question["header"]?.ToString() ?? "Вопрос GPT";
                        string prompt = question["question"]?.ToString() ?? "Уточни, пожалуйста.";
                        var options = new List<(string Label, string Description, bool IsOther)>();
                        if (question["options"] is JsonArray choices)
                        {
                            foreach (JsonNode? choice in choices)
                            {
                                if (choice is null) continue;
                                options.Add((
                                    choice["label"]?.ToString() ?? "",
                                    choice["description"]?.ToString() ?? "",
                                    choice["isOther"]?.GetValue<bool>() ?? false));
                            }
                        }

                        string optionText = string.Join(Environment.NewLine, options.Select(x =>
                            x.Label + (string.IsNullOrWhiteSpace(x.Description) ? "" : " — " + x.Description) +
                            (x.IsOther ? " (свой ответ)" : "")));
                        var dialog = new QuestionDialog(header, prompt,
                            string.IsNullOrWhiteSpace(optionText)
                                ? Array.Empty<string>()
                                : optionText.Split(Environment.NewLine))
                        {
                            Owner = this
                        };

                        bool accepted = dialog.ShowDialog() == true;
                        string answer = accepted ? dialog.Answer : "";
                        var selectedAnswers = new JsonArray();
                        if (accepted && answer.Length > 0)
                        {
                            var match = options.FirstOrDefault(x =>
                                string.Equals(x.Label, answer, StringComparison.OrdinalIgnoreCase));
                            selectedAnswers.Add(string.IsNullOrWhiteSpace(match.Label) ? answer : match.Label);
                        }

                        answers[id] = new JsonObject
                        {
                            ["answers"] = selectedAnswers
                        };
                    }
                }

                await _client!.RespondToServerRequestAsync(e.Id,
                    new JsonObject { ["answers"] = answers });
                AddActivity("GPT получил ответы на уточняющие вопросы.");
                return;
            }

            if (e.Method == "mcpServer/elicitation/request")
            {
                string mode = e.Parameters["mode"]?.ToString() ?? "";
                if (mode == "url")
                {
                    string url = e.Parameters["url"]?.ToString() ?? "";
                    string message = e.Parameters["message"]?.ToString()
                                     ?? "MCP-сервер запрашивает переход по ссылке.";
                    bool accepted = MessageBox.Show(this,
                        message + "\n\nОткрыть ссылку авторизации?",
                        "Запрос внешнего инструмента", MessageBoxButton.YesNo,
                        MessageBoxImage.Question) == MessageBoxResult.Yes;
                    if (accepted && Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) &&
                        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
                    {
                        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
                        await _client!.RespondToServerRequestAsync(e.Id,
                            new JsonObject { ["action"] = "accept", ["content"] = new JsonObject() });
                    }
                    else
                    {
                        await _client!.RespondToServerRequestAsync(e.Id,
                            new JsonObject { ["action"] = "decline", ["content"] = null });
                    }
                }
                else
                {
                    await _client!.RespondToServerRequestAsync(e.Id,
                        new JsonObject { ["action"] = "decline", ["content"] = null });
                    AddActivity("Форму MCP отклонили: универсальный редактор форм ещё не подключён.");
                }
                return;
            }

            if (e.Method == "item/permissions/requestApproval")
            {
                JsonObject requested = e.Parameters["permissions"] as JsonObject ?? new JsonObject();
                bool accept;
                if (AutonomousCheck.IsChecked == true)
                    accept = true;
                else
                {
                    string reason = e.Parameters["reason"]?.ToString() ??
                                    "GPT запрашивает дополнительные разрешения на файлы или сеть.";
                    var result = MessageBox.Show(this,
                        reason + "\n\nЗапрошенные разрешения:\n" + requested.ToJsonString() +
                        "\n\nВыдать эти разрешения на текущий ход?",
                        "Дополнительные разрешения Codex", MessageBoxButton.YesNo,
                        MessageBoxImage.Question);
                    accept = result == MessageBoxResult.Yes;
                }

                JsonObject granted = accept
                    ? (JsonObject)requested.DeepClone()
                    : new JsonObject();
                await _client!.RespondToServerRequestAsync(e.Id, new JsonObject
                {
                    ["permissions"] = granted,
                    ["scope"] = "turn"
                });
                AddActivity(accept
                    ? "Дополнительные разрешения выданы на текущий ход."
                    : "Дополнительные разрешения отклонены.");
                return;
            }

            await _client!.RejectServerRequestAsync(e.Id, -32601,
                "Этот запрос пока не поддерживается клиентом GPT Workstation.");
            AddActivity("Получен неподдерживаемый запрос Codex: " + e.Method);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Ошибка обработки запроса разрешения Codex", ex);
            AddActivity("Ошибка разрешения: " + ex.Message);
        }
    }

    private void Client_StandardErrorReceived(object? sender, AppServerTextEventArgs e)
    {
        Dispatcher.InvokeAsync(() => AddActivity("Codex: " + e.Text));
    }

    private void UpdatePermissionDescription()
    {
        PermissionDescription.Text = AutonomousCheck.IsChecked == true
            ? "Полный доступ к компьютеру и сети. Команды и изменения выполняются без отдельных подтверждений."
            : "Запись ограничена выбранной папкой. Чтение доступно для анализа зависимостей; расширенные действия требуют подтверждения.";
    }

    private string GetWorkspaceOrDefault()
    {
        if (Directory.Exists(_settings.WorkspacePath))
            return _settings.WorkspacePath;
        return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    private void AddActivity(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(() => AddActivity(text));
            return;
        }

        _activities.Add($"[{DateTime.Now:HH:mm:ss}] {text}");
        while (_activities.Count > 400)
            _activities.RemoveAt(0);
        if (ActivityList.Items.Count > 0)
            ActivityList.ScrollIntoView(ActivityList.Items[ActivityList.Items.Count - 1]);
    }

    private void ScrollChatToEnd()
    {
        Dispatcher.InvokeAsync(() => ChatScrollViewer.ScrollToEnd());
    }

    private void SetStatus(string text)
    {
        StatusText.Text = text;
        AppPaths.Log(text);
    }

    private void ShowError(string title, Exception exception)
    {
        AppPaths.Log(title, exception);
        AddActivity(title + ": " + exception.Message);
        SetStatus(exception.Message);
        MessageBox.Show(this, exception.Message, title, MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private UserSettings LoadSettings()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
                return JsonSerializer.Deserialize<UserSettings>(
                           File.ReadAllText(AppPaths.SettingsFile)) ?? new UserSettings();
        }
        catch (Exception ex)
        {
            AppPaths.Log("Не удалось прочитать настройки", ex);
        }
        return new UserSettings();
    }

    private void SaveSettings()
    {
        try
        {
            _settings.ThreadId = _threadId;
            _settings.AutonomousMode = AutonomousCheck.IsChecked == true;
            File.WriteAllText(AppPaths.SettingsFile,
                JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            AppPaths.Log("Не удалось сохранить настройки", ex);
        }
    }

    private sealed class UserSettings
    {
        public string WorkspacePath { get; set; } = "";
        public string? ThreadId { get; set; }
        public string? ModelId { get; set; }
        public bool AutonomousMode { get; set; } = true;
    }
}
