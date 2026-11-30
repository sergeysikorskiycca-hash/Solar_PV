using System;
using System.Windows;
using ExplorerTemplate.WorkspaceAdmin;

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
            ? "Введите сохранённые учётные данные администратора."
            : "Первый вход: задайте логин и пароль администратора (не менее 8 символов).";
        AdminLogin.Focus();
    }

    private void Login_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!AdminCredentialsStore.AuthenticateOrCreate(
                    AdminLogin.Text, AdminPassword.Password, out bool created))
            {
                MessageBox.Show("Неверный логин или пароль.", "Вход не выполнен",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                AdminPassword.Clear();
                AdminPassword.Focus();
                return;
            }

            if (created)
                MessageBox.Show("Учётная запись администратора создана и сохранена в Data/Settings.",
                    "Первичная настройка", MessageBoxButton.OK, MessageBoxImage.Information);

            var adminWindow = new WorkspaceAdminWindow { Owner = Owner };
            Hide();
            adminWindow.ShowDialog();
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Ошибка входа", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
