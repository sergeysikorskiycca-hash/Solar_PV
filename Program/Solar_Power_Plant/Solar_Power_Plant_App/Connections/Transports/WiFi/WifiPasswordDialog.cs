using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SolarPowerPlant;

namespace SolarPowerPlant.Connections.Transports.WiFi;

public sealed class WifiPasswordDialog : Window
{
    private readonly PasswordBox _passwordBox;

    public string Password => _passwordBox.Password;

    public WifiPasswordDialog(string ssid)
    {
        Title = "Подключение к Wi-Fi коммутатора";
        Width = 430;
        Height = 220;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.FindResource("SystemWindowBackground");
        Foreground = (Brush)Application.Current.FindResource("SystemWindowText");

        _passwordBox = new PasswordBox
        {
            MinHeight = 32,
            Margin = new Thickness(0, 8, 0, 14),
            Padding = new Thickness(8, 5, 8, 5),
            FontSize = 14
        };

        var content = new StackPanel { Margin = new Thickness(18) };
        content.Children.Add(new TextBlock
        {
            Text = $"Для подключения к сети «{ssid}» введите пароль:",
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(_passwordBox);
        content.Children.Add(new TextBlock
        {
            Text = "Пароль сохранит Windows в профиле Wi-Fi. Программа его не сохраняет.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
            Margin = new Thickness(0, 0, 0, 12)
        });

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var cancel = new Button
        {
            Content = "Отмена",
            MinWidth = 90,
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 8, 0),
            IsCancel = true
        };
        var connect = new Button
        {
            Content = "Подключиться",
            MinWidth = 120,
            Padding = new Thickness(10, 5, 10, 5),
            IsDefault = true
        };
        connect.Click += (_, _) =>
        {
            if (_passwordBox.Password.Length is < 8 or > 63)
            {
                SystemDialog.Show(this, "Пароль WPA2 должен содержать от 8 до 63 символов.",
                    Title, MessageBoxButton.OK, MessageBoxImage.Information);
                _passwordBox.Focus();
                return;
            }

            DialogResult = true;
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(connect);
        content.Children.Add(buttons);
        Content = content;
        Loaded += (_, _) => _passwordBox.Focus();
    }
}
