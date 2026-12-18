namespace MailClient;

public sealed class AccountSetupForm : Form
{
    private static readonly string[] Providers =
    [
        "Gmail",
        "Outlook.com / Hotmail",
        "Yahoo Mail",
        "iCloud Mail",
        "Яндекс Почта",
        "Mail.ru",
        "AOL Mail",
        "Другой сервис (IMAP/SMTP)"
    ];

    private readonly MailClientSettings _settings;
    private readonly ComboBox _accounts = new();
    private readonly ComboBox _provider = new();
    private readonly TextBox _email = new();
    private readonly TextBox _displayName = new();
    private readonly TextBox _password = new();
    private readonly CheckBox _autoOpen = new();
    private readonly Label _status = new();
    private readonly Button _addButton = new();
    private readonly Button _openButton = new();
    private readonly Button _deleteButton = new();

    public MailAccount? SelectedAccount { get; private set; }
    public bool SettingsChanged { get; private set; }

    public AccountSetupForm(MailClientSettings settings, bool darkTheme)
    {
        _settings = settings;

        Text = "Почтовые аккаунты";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(620, 510);
        Font = new Font("Segoe UI", 9F);

        BuildLayout();
        LoadAccounts();
        ApplyTheme(darkTheme);
    }

    private void BuildLayout()
    {
        var heading = new Label
        {
            Text = "Открытие почтового ящика",
            Font = new Font("Segoe UI", 15F, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(24, 20)
        };
        Controls.Add(heading);

        AddLabel("Сохранённые аккаунты", 24, 68);
        _accounts.Location = new Point(24, 91);
        _accounts.Size = new Size(572, 30);
        _accounts.DropDownStyle = ComboBoxStyle.DropDownList;
        _accounts.SelectedIndexChanged += (_, _) => LoadSelectedAccount();
        Controls.Add(_accounts);

        AddLabel("Почтовый сервис", 24, 137);
        _provider.Location = new Point(24, 160);
        _provider.Size = new Size(572, 30);
        _provider.DropDownStyle = ComboBoxStyle.DropDownList;
        _provider.Items.AddRange(Providers);
        _provider.SelectedIndex = 0;
        Controls.Add(_provider);

        AddLabel("Адрес электронной почты", 24, 203);
        _email.Location = new Point(24, 226);
        _email.Size = new Size(572, 29);
        Controls.Add(_email);

        AddLabel("Имя аккаунта (необязательно)", 24, 267);
        _displayName.Location = new Point(24, 290);
        _displayName.Size = new Size(572, 29);
        Controls.Add(_displayName);

        AddLabel("Пароль / пароль приложения", 24, 331);
        _password.Location = new Point(24, 354);
        _password.Size = new Size(572, 29);
        _password.UseSystemPasswordChar = true;
        Controls.Add(_password);

        _autoOpen.Text = "Автоматически открывать выбранный ящик при запуске";
        _autoOpen.AutoSize = true;
        _autoOpen.Location = new Point(24, 397);
        _autoOpen.Checked = _settings.AutoOpenMailbox;
        Controls.Add(_autoOpen);

        _status.Location = new Point(24, 427);
        _status.Size = new Size(572, 34);
        _status.Text = "Пароль пока не сохраняется. Подключение к почте будет добавлено отдельно.";
        Controls.Add(_status);

        _addButton.Text = "Добавить аккаунт";
        _addButton.SetBounds(24, 469, 142, 30);
        _addButton.Click += (_, _) => AddAccount();
        Controls.Add(_addButton);

        _openButton.Text = "Открыть ящик";
        _openButton.SetBounds(174, 469, 130, 30);
        _openButton.Click += (_, _) => OpenSelected();
        Controls.Add(_openButton);

        _deleteButton.Text = "Удалить";
        _deleteButton.SetBounds(312, 469, 90, 30);
        _deleteButton.Click += (_, _) => DeleteSelected();
        Controls.Add(_deleteButton);

        var cancelButton = new Button
        {
            Text = "Закрыть",
            DialogResult = DialogResult.Cancel
        };
        cancelButton.SetBounds(506, 469, 90, 30);
        Controls.Add(cancelButton);
        CancelButton = cancelButton;
    }

    private void AddLabel(string text, int x, int y)
    {
        Controls.Add(new Label
        {
            Text = text,
            AutoSize = true,
            Location = new Point(x, y)
        });
    }

    private void LoadAccounts()
    {
        _accounts.Items.Clear();
        foreach (var account in _settings.Accounts)
            _accounts.Items.Add(account);

        _accounts.DisplayMember = nameof(MailAccount.Email);

        var selected = _settings.Accounts.FindIndex(
            account => account.Id == _settings.SelectedAccountId);
        if (_accounts.Items.Count > 0)
            _accounts.SelectedIndex = selected >= 0 ? selected : 0;

        UpdateButtons();
    }

    private void LoadSelectedAccount()
    {
        if (_accounts.SelectedItem is not MailAccount account)
        {
            UpdateButtons();
            return;
        }

        _provider.SelectedItem = account.Provider;
        if (_provider.SelectedIndex < 0)
            _provider.SelectedIndex = Providers.Length - 1;

        _email.Text = account.Email;
        _displayName.Text = account.DisplayName;
        _password.Clear();
        UpdateButtons();
    }

    private void AddAccount()
    {
        var email = _email.Text.Trim();
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
        {
            MessageBox.Show(this, "Укажите корректный адрес электронной почты.",
                "Проверка данных", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _email.Focus();
            return;
        }

        var existing = _settings.Accounts.FirstOrDefault(
            account => string.Equals(account.Email, email, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            MessageBox.Show(this, "Этот адрес уже есть в списке аккаунтов.",
                "Аккаунт уже добавлен", MessageBoxButtons.OK, MessageBoxIcon.Information);
            _accounts.SelectedItem = existing;
            return;
        }

        var account = new MailAccount
        {
            Provider = _provider.SelectedItem?.ToString() ?? Providers[0],
            Email = email,
            DisplayName = _displayName.Text.Trim()
        };

        _settings.Accounts.Add(account);
        _settings.SelectedAccountId = account.Id;
        _settings.AutoOpenMailbox = _autoOpen.Checked;
        AccountStore.Save(_settings);
        SettingsChanged = true;
        LoadAccounts();
        _accounts.SelectedItem = account;
        _password.Clear();
        _status.Text = "Аккаунт добавлен в локальный список.";
    }

    private void OpenSelected()
    {
        if (_accounts.SelectedItem is not MailAccount account)
        {
            MessageBox.Show(this, "Сначала добавьте или выберите аккаунт.",
                "Нет выбранного аккаунта", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _settings.SelectedAccountId = account.Id;
        _settings.AutoOpenMailbox = _autoOpen.Checked;
        AccountStore.Save(_settings);
        SettingsChanged = true;
        SelectedAccount = account;
        DialogResult = DialogResult.OK;
        Close();
    }

    private void DeleteSelected()
    {
        if (_accounts.SelectedItem is not MailAccount account)
            return;

        var answer = MessageBox.Show(this,
            $"Удалить аккаунт {account.Email} из списка?",
            "Удаление аккаунта",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);

        if (answer != DialogResult.Yes)
            return;

        _settings.Accounts.Remove(account);
        if (_settings.SelectedAccountId == account.Id)
            _settings.SelectedAccountId = null;

        AccountStore.Save(_settings);
        SettingsChanged = true;
        LoadAccounts();
        _email.Clear();
        _displayName.Clear();
        _password.Clear();
    }

    private void UpdateButtons()
    {
        _openButton.Enabled = _accounts.SelectedItem is MailAccount;
        _deleteButton.Enabled = _accounts.SelectedItem is MailAccount;
    }

    private void ApplyTheme(bool dark)
    {
        var background = dark
            ? Color.FromArgb(38, 40, 43)
            : Color.FromArgb(248, 249, 250);
        var foreground = dark
            ? Color.FromArgb(238, 240, 242)
            : Color.FromArgb(35, 38, 42);
        var field = dark
            ? Color.FromArgb(52, 55, 59)
            : Color.White;

        BackColor = background;
        ForeColor = foreground;
        foreach (Control control in Controls)
        {
            control.ForeColor = foreground;
            if (control is TextBox || control is ComboBox)
            {
                control.BackColor = field;
            }
            else if (control is Button)
            {
                control.BackColor = dark
                    ? Color.FromArgb(62, 66, 71)
                    : Color.FromArgb(232, 235, 238);
            }
            else
            {
                control.BackColor = background;
            }
        }
    }
}
