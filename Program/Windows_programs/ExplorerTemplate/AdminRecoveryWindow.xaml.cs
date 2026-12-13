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
                    RecoveryLogin.Text, RecoveryCode.Text, NewPassword.Password,
                    out string? newRecoveryCode))
            {
                MessageBox.Show("Логин или кодовое слово восстановления не совпадает. Проверьте введённые данные.",
                    "Восстановление не выполнено", MessageBoxButton.OK, MessageBoxImage.Warning);
                RecoveryCode.Clear();
                RecoveryCode.Focus();
                return;
            }

            try { AdminCredentialsStore.ClearRememberedPassword(); } catch { }

            if (newRecoveryCode is not null)
            {
                bool copied = false;
                try
                {
                    Clipboard.SetText(newRecoveryCode);
                    copied = true;
                }
                catch
                {
                    // The new one-time code remains visible in the message.
                }

                MessageBox.Show(
                    "Пароль администратора изменён. Использованный одноразовый код больше не действует.\n\n" +
                    "НОВЫЙ КОД ВОССТАНОВЛЕНИЯ:\n" + newRecoveryCode +
                    (copied ? "\n\nКод также скопирован в буфер обмена." : "") +
                    "\n\nСохраните новый код отдельно от компьютера.",
                    "Доступ восстановлен", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                MessageBox.Show(
                    "Пароль администратора изменён. Ваше кодовое слово восстановления осталось прежним. " +
                    "При следующем входе введите новый пароль; после успешного входа он будет запомнен.",
                    "Доступ восстановлен", MessageBoxButton.OK, MessageBoxImage.Information);
            }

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
