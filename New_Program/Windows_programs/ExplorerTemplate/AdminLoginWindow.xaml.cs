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
        AdminLogin.Focus();
    }

    private void Login_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(AdminLogin.Text) ||
            string.IsNullOrWhiteSpace(AdminPassword.Password))
        {
            MessageBox.Show(
                this,
                "Введите логин и пароль администратора.",
                "Вход в админпанель",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        MessageBox.Show(
            this,
            "Форма входа создана, но проверка учётных данных администратора ещё не настроена.",
            "Вход в админпанель",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
