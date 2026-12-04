using System;
using System.Windows;

namespace ExplorerTemplate;

public partial class AdminLoginWindow : Window
{
    public AdminLoginWindow()
    {
        InitializeComponent();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        HintText.Text = AdminCredentialsStore.HasCredentials
            ? "Если пароль уже сохранён на этом компьютере, он подставится автоматически. Удалить его можно через настройки администратора."
            : "Первый вход: задайте логин и пароль администратора (не менее 8 символов). После создания будет показан код восстановления.";

        bool hasRememberedUsername =
            AdminCredentialsStore.TryGetStoredUsername(out string rememberedUsername);
        if (hasRememberedUsername)
            AdminLogin.Text = rememberedUsername;

        bool hasRememberedPassword =
            AdminCredentialsStore.TryGetRememberedPassword(out string rememberedPassword);
        if (hasRememberedPassword)
            AdminPassword.Text = rememberedPassword;

        if (hasRememberedUsername || hasRememberedPassword)
            AdminPassword.Focus();
        else
            AdminLogin.Focus();
    }

    private void Login_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!AdminCredentialsStore.AuthenticateOrCreate(
                    AdminLogin.Text, AdminPassword.Text,
                    out bool created, out string? recoveryCode))
            {
                AdminCredentialsStore.ClearRememberedPassword();
                MessageBox.Show("Неверный логин или пароль.", "Вход не выполнен",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                AdminPassword.Clear();
                AdminPassword.Focus();
                return;
            }

            try
            {
                AdminCredentialsStore.SaveRememberedPassword(AdminPassword.Text);
            }
            catch (Exception cacheException)
            {
                MessageBox.Show(
                    "Вход выполнен, но не удалось сохранить пароль для автоматической подстановки.\n\n" +
                    cacheException.Message,
                    "Пароль не сохранён", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            if (recoveryCode is not null)
            {
                string heading = created
                    ? "Учётная запись администратора создана."
                    : "Для этой учётной записи создан код восстановления.";
                bool copied = false;
                try
                {
                    Clipboard.SetText(recoveryCode);
                    copied = true;
                }
                catch
                {
                    // The code remains visible in the message if clipboard access is unavailable.
                }

                MessageBox.Show(
                    heading + "\n\nКОД ВОССТАНОВЛЕНИЯ:\n" + recoveryCode +
                    (copied ? "\n\nКод также скопирован в буфер обмена." : "") +
                    "\n\nЗапишите его отдельно от компьютера. Позже в настройках администратора " +
                    "можно заменить его собственным кодовым словом.",
                    "Сохраните код восстановления", MessageBoxButton.OK, MessageBoxImage.Information);
            }

            if (Owner is MainWindow mainWindow)
                mainWindow.EnableWorkspaceAdminMode();

            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Ошибка входа", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Recovery_Click(object sender, RoutedEventArgs e)
    {
        if (!AdminCredentialsStore.HasCredentials)
        {
            MessageBox.Show("Сначала создайте учётную запись администратора.",
                "Восстановление недоступно", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var recoveryWindow = new AdminRecoveryWindow(AdminLogin.Text) { Owner = this };
        if (recoveryWindow.ShowDialog() == true)
        {
            AdminPassword.Clear();
            HintText.Text = "Пароль изменён. Введите новый пароль для входа.";
            AdminPassword.Focus();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
