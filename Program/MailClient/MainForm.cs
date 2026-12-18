namespace MailClient;

public sealed class MainForm : Form
{
    private readonly MenuStrip _menu = new();
    private readonly Panel _workspace = new();
    private readonly Label _workspaceMessage = new();
    private readonly ToolStripMenuItem _darkThemeItem = new("Тёмная");
    private readonly ToolStripMenuItem _lightThemeItem = new("Светлая");
    private readonly MailClientSettings _settings;
    private bool _isDarkTheme = true;

    public MainForm()
    {
        Text = "Почтовик";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(800, 500);
        Size = new Size(1100, 700);
        Font = new Font("Segoe UI", 9F);

        _settings = AccountStore.Load();
        BuildMenu();

        _workspace.Dock = DockStyle.Fill;
        _workspaceMessage.Dock = DockStyle.Fill;
        _workspaceMessage.TextAlign = ContentAlignment.MiddleCenter;
        _workspaceMessage.Font = new Font("Segoe UI", 12F);
        _workspace.Controls.Add(_workspaceMessage);

        Controls.Add(_workspace);
        Controls.Add(_menu);
        MainMenuStrip = _menu;

        ApplyTheme(true);

        if (_settings.AutoOpenMailbox && _settings.SelectedAccountId is Guid accountId)
        {
            var account = _settings.Accounts.FirstOrDefault(item => item.Id == accountId);
            if (account is not null)
                ShowMailboxPlaceholder(account);
        }
        else
        {
            _workspaceMessage.Text = "Добро пожаловать! Добавьте или выберите почтовый аккаунт.";
        }
    }

    private void BuildMenu()
    {
        var fileMenu = new ToolStripMenuItem("Файл");
        var accountsItem = new ToolStripMenuItem("Почтовые аккаунты...");
        accountsItem.Click += (_, _) => OpenAccountSetup();
        var exitItem = new ToolStripMenuItem("Выход");
        exitItem.Click += (_, _) => Close();
        fileMenu.DropDownItems.Add(accountsItem);
        fileMenu.DropDownItems.Add(new ToolStripSeparator());
        fileMenu.DropDownItems.Add(exitItem);

        var accountsButton = new ToolStripButton("Почтовые аккаунты");
        accountsButton.DisplayStyle = ToolStripItemDisplayStyle.Text;
        accountsButton.ToolTipText = "Добавить, выбрать или открыть почтовый аккаунт";
        accountsButton.Click += (_, _) => OpenAccountSetup();

        var viewMenu = new ToolStripMenuItem("Вид");
        var themeMenu = new ToolStripMenuItem("Тема");
        _darkThemeItem.Click += (_, _) => ApplyTheme(true);
        _lightThemeItem.Click += (_, _) => ApplyTheme(false);
        themeMenu.DropDownItems.AddRange(new ToolStripItem[]
        {
            _darkThemeItem,
            _lightThemeItem
        });
        viewMenu.DropDownItems.Add(themeMenu);

        var helpMenu = new ToolStripMenuItem("Справка");
        var aboutItem = new ToolStripMenuItem("О программе");
        aboutItem.Click += (_, _) =>
            MessageBox.Show(
                this,
                "Минималистичный почтовый клиент. Подключение к почтовым серверам будет добавлено следующим этапом.",
                "О программе",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        helpMenu.DropDownItems.Add(aboutItem);

        _menu.Items.AddRange(new ToolStripItem[]
        {
            fileMenu,
            accountsButton,
            viewMenu,
            helpMenu
        });
        _menu.Dock = DockStyle.Top;
    }

    private void OpenAccountSetup()
    {
        using var dialog = new AccountSetupForm(_settings, _isDarkTheme);
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.SelectedAccount is not null)
        {
            ShowMailboxPlaceholder(dialog.SelectedAccount);
        }
        else if (_settings.AutoOpenMailbox && _settings.SelectedAccountId is Guid selectedId)
        {
            var selected = _settings.Accounts.FirstOrDefault(item => item.Id == selectedId);
            if (selected is not null)
                _workspaceMessage.Text = $"Выбран аккаунт: {selected.Email}\nПодключение к серверу почты ещё не реализовано.";
        }
    }

    private void ShowMailboxPlaceholder(MailAccount account)
    {
        _workspaceMessage.Text =
            $"Почтовый ящик: {account.Email}\n\nПодключение к почтовому серверу будет реализовано следующим этапом.";
    }

    private void ApplyTheme(bool dark)
    {
        _isDarkTheme = dark;

        var background = dark
            ? Color.FromArgb(38, 40, 43)
            : Color.FromArgb(248, 249, 250);
        var foreground = dark
            ? Color.FromArgb(238, 240, 242)
            : Color.FromArgb(35, 38, 42);
        var menuBackground = dark
            ? Color.FromArgb(48, 51, 55)
            : Color.FromArgb(240, 242, 244);

        BackColor = background;
        ForeColor = foreground;
        _workspace.BackColor = background;
        _workspaceMessage.BackColor = background;
        _workspaceMessage.ForeColor = foreground;
        _menu.BackColor = menuBackground;
        _menu.ForeColor = foreground;

        foreach (ToolStripItem item in _menu.Items)
            ApplyItemTheme(item, menuBackground, foreground);

        _menu.Renderer = new ToolStripProfessionalRenderer(
            new MailColorTable(dark));

        _darkThemeItem.Checked = _isDarkTheme;
        _lightThemeItem.Checked = !_isDarkTheme;
        Invalidate(true);
    }

    private static void ApplyItemTheme(
        ToolStripItem item,
        Color background,
        Color foreground)
    {
        item.BackColor = background;
        item.ForeColor = foreground;

        if (item is ToolStripDropDownItem dropDown)
        {
            dropDown.DropDown.BackColor = background;
            dropDown.DropDown.ForeColor = foreground;

            foreach (ToolStripItem child in dropDown.DropDownItems)
                ApplyItemTheme(child, background, foreground);
        }
    }

    private sealed class MailColorTable(bool dark) : ProfessionalColorTable
    {
        private readonly Color _surface = dark
            ? Color.FromArgb(48, 51, 55)
            : Color.FromArgb(240, 242, 244);
        private readonly Color _border = dark
            ? Color.FromArgb(72, 76, 81)
            : Color.FromArgb(210, 214, 219);
        private readonly Color _selected = dark
            ? Color.FromArgb(67, 72, 78)
            : Color.FromArgb(220, 225, 230);

        public override Color ToolStripDropDownBackground => _surface;
        public override Color ImageMarginGradientBegin => _surface;
        public override Color ImageMarginGradientMiddle => _surface;
        public override Color ImageMarginGradientEnd => _surface;
        public override Color MenuBorder => _border;
        public override Color MenuItemBorder => _border;
        public override Color MenuItemSelected => _selected;
        public override Color MenuItemSelectedGradientBegin => _selected;
        public override Color MenuItemSelectedGradientEnd => _selected;
        public override Color MenuItemPressedGradientBegin => _selected;
        public override Color MenuItemPressedGradientEnd => _selected;
        public override Color SeparatorDark => _border;
        public override Color SeparatorLight => _surface;
    }
}
