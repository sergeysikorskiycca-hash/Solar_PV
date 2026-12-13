using System.Windows;
using System.Windows.Controls;

namespace SolarPowerPlant;

internal static class SystemDialog
{
    public static MessageBoxResult Show(
        string message,
        string caption,
        MessageBoxButton buttons = MessageBoxButton.OK,
        MessageBoxImage image = MessageBoxImage.None) =>
        Show(null, message, caption, buttons, image);

    public static MessageBoxResult Show(
        Window? owner,
        string message,
        string caption,
        MessageBoxButton buttons = MessageBoxButton.OK,
        MessageBoxImage image = MessageBoxImage.None)
    {
        var effectiveOwner = owner ??
            (Application.Current?.MainWindow is { IsVisible: true } mainWindow ? mainWindow : null);

        var dialog = new Window
        {
            Title = caption,
            Width = 500,
            MinWidth = 360,
            MaxWidth = 680,
            MinHeight = 150,
            MaxHeight = 620,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            WindowStartupLocation = effectiveOwner is null
                ? WindowStartupLocation.CenterScreen
                : WindowStartupLocation.CenterOwner
        };
        if (effectiveOwner is not null)
            dialog.Owner = effectiveOwner;

        var root = new DockPanel { Margin = new Thickness(18) };
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };
        DockPanel.SetDock(actions, Dock.Bottom);
        root.Children.Add(actions);

        var content = new StackPanel { Margin = new Thickness(2) };
        var hint = image switch
        {
            MessageBoxImage.Error => "Ошибка",
            MessageBoxImage.Warning => "Внимание",
            MessageBoxImage.Information => "Информация",
            MessageBoxImage.Question => "Подтверждение",
            _ => string.Empty
        };
        if (!string.IsNullOrEmpty(hint))
        {
            content.Children.Add(new TextBlock
            {
                Text = hint,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 8)
            });
        }

        var messageText = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 620
        };
        var messageScroll = new ScrollViewer
        {
            Content = messageText,
            MaxHeight = 420,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        content.Children.Add(messageScroll);
        root.Children.Add(content);
        dialog.Content = root;

        var choices = buttons switch
        {
            MessageBoxButton.OK => new[] { (MessageBoxResult.OK, "ОК") },
            MessageBoxButton.OKCancel => new[]
            {
                (MessageBoxResult.OK, "ОК"),
                (MessageBoxResult.Cancel, "Отмена")
            },
            MessageBoxButton.YesNo => new[]
            {
                (MessageBoxResult.Yes, "Да"),
                (MessageBoxResult.No, "Нет")
            },
            MessageBoxButton.YesNoCancel => new[]
            {
                (MessageBoxResult.Yes, "Да"),
                (MessageBoxResult.No, "Нет"),
                (MessageBoxResult.Cancel, "Отмена")
            },
            _ => new[] { (MessageBoxResult.OK, "ОК") }
        };

        foreach (var (result, label) in choices)
        {
            var button = new Button
            {
                Content = label,
                MinWidth = 86,
                Margin = new Thickness(8, 0, 0, 0),
                IsDefault = result == choices[0].Item1,
                IsCancel = result == MessageBoxResult.Cancel ||
                    (buttons == MessageBoxButton.YesNo && result == MessageBoxResult.No)
            };
            button.Click += (_, _) =>
            {
                dialog.Tag = result;
                dialog.DialogResult = true;
            };
            actions.Children.Add(button);
        }

        dialog.ShowDialog();
        return dialog.Tag is MessageBoxResult dialogResult
            ? dialogResult
            : MessageBoxResult.None;
    }
}
