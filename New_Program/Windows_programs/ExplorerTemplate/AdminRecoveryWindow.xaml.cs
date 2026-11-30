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
                    out string newRecoveryCode))
            {
                MessageBox.Show("Логин или код восстановления не совпадает. Проверьте введённые данные.",
                    "Восстановление не выполнено", MessageBoxButton.OK, MessageBoxImage.Warning);
                RecoveryCode.Clear();
                RecoveryCode.Focus();
                return;
            }

            bool copied = false;
            try
            {
                Clipboard.SetText(newRecoveryCode);
                copied = true;
            }
            catch
            {
                // The code remains visible in the message if clipboard access is unavailable.
            }

            MessageBox.Show(
                "Пароль администратора изменён. Старый код восстановления больше не действует.\n\n" +
                "НОВЫЙ КОД ВОССТАНОВЛЕНИЯ:\n" + newRecoveryCode +
                (copied ? "\n\nКод также скопирован в буфер обмена." : "") +
                "\n\nЗапишите его и храните отдельно от компьютера. Повторно программа его не покажет.",
                "Доступ восстановлен", MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Ошибка восстановления",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
