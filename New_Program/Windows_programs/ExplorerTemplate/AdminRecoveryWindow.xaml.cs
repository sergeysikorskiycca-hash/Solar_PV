using System;
using System.Windows;

namespace ExplorerTemplate;

public partial class AdminRecoveryWindow : Window
{
    public AdminRecoveryWindow(string? username = null)
    {
        InitializeComponent();
        RecoveryLogin.Text = username ?? "";
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (!string.Equals(NewPassword.Password, ConfirmPassword.Password, StringComparison.Ordinal))
        {
            MessageBox.Show("Новые пароли не совпадают.", "Проверьте пароль",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            ConfirmPassword.Clear();
            ConfirmPassword.Focus();
            return;
        }

        try
        {
            if (!AdminCredentialsStore.ResetPasswordWithRecovery(
                    RecoveryLogin.Text, RecoveryCode.Text, NewPassword.Password))
            {
                MessageBox.Show("Логин или кодовое слово восстановления не совпадает. Проверьте введённые данные.",
                    "Восстановление не выполнено", MessageBoxButton.OK, MessageBoxImage.Warning);
                RecoveryCode.Clear();
                RecoveryCode.Focus();
                return;
            }

            try { AdminCredentialsStore.ClearRememberedPassword(); } catch { }
            MessageBox.Show(
                "Пароль администратора изменён. Кодовое слово восстановления осталось прежним. " +
                "При следующем входе введите новый пароль; после успешного входа он будет запомнен.",
                "Доступ восстановлен", MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Ошибка восстановления",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
