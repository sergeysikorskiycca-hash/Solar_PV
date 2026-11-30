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
            ? "Введите сохранённые учётные данные администратора. Если пароль забыт, используйте одноразовый код восстановления."
            : "Первый вход: задайте логин и пароль администратора (не менее 8 символов). После создания будет показан код восстановления.";
        AdminLogin.Focus();
    }

    private void Login_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!AdminCredentialsStore.AuthenticateOrCreate(
                    AdminLogin.Text, AdminPassword.Password,
                    out bool created, out string? recoveryCode))
            {
                MessageBox.Show("Неверный логин или пароль.", "Вход не выполнен",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                AdminPassword.Clear();
                AdminPassword.Focus();
                return;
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
                    "\n\nЗапишите его и храните отдельно от компьютера. " +
                    "Программа хранит только защищённый хэш и больше не покажет этот код.",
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
            HintText.Text = "Пароль изменён. Войдите с новым паролем.";
            AdminPassword.Focus();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
