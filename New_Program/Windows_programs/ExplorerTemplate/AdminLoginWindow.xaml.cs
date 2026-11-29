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
        // На текущем этапе вход без проверки логина и пароля.
        // Открываем отдельный экземпляр основного окна как рабочую копию админпанели.
        var adminWindow = new MainWindow(isAdministratorMode: true);
        adminWindow.Show();
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
