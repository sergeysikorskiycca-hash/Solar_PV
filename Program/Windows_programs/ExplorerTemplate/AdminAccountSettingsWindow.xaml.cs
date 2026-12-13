using System;
using System.Windows;

namespace ExplorerTemplate;

public partial class AdminAccountSettingsWindow : Window
{
    public AdminAccountSettingsWindow()
    {
        InitializeComponent();

        if (AdminCredentialsStore.TryGetRememberedRecoveryWord(out string rememberedRecoveryWord))
            RecoveryWord.Text = rememberedRecoveryWord;
    }

    private void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string newPassword = NewPassword.Password;
            AdminCredentialsStore.SetPasswordWithoutAuthentication(newPassword);

            try
            {
                AdminCredentialsStore.SaveRememberedPassword(newPassword);
                MessageBox.Show(
                    "Пароль администратора изменён. Новый пароль сохранён для автоматической подстановки.",
                    "Пароль изменён", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception cacheException)
            {
                try { AdminCredentialsStore.ClearRememberedPassword(); } catch { }
                MessageBox.Show(
                    "Пароль администратора изменён, но автоматическую подстановку сохранить не удалось. " +
                    "При следующем входе введите новый пароль вручную.\n\n" + cacheException.Message,
                    "Пароль изменён", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            NewPassword.Clear();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Не удалось изменить пароль",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            NewPassword.Focus();
        }
    }

    private void SaveRecoveryWord_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string recoveryWord = RecoveryWord.Text;
            AdminCredentialsStore.SetRecoveryCode(recoveryWord);

            try
            {
                AdminCredentialsStore.SaveRememberedRecoveryWord(recoveryWord);
                MessageBox.Show(
                    "Кодовое слово для восстановления сохранено. Оно будет отображаться в этом поле и после следующих запусков программы. Старый код восстановления больше не действует.",
                    "Кодовое слово сохранено", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception cacheException)
            {
                try { AdminCredentialsStore.ClearRememberedRecoveryWord(); } catch { }
                MessageBox.Show(
                    "Кодовое слово сохранено и уже действует, но Windows не позволила сохранить его для отображения после перезапуска. Введите его снова после следующего запуска.\n\n" +
                    cacheException.Message,
                    "Кодовое слово сохранено не полностью", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Не удалось сохранить кодовое слово",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            RecoveryWord.Focus();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
