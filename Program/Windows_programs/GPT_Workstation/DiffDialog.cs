using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GPTWorkstation;

public sealed class DiffDialog : Window
{
    private readonly string _diff;

    public DiffDialog(string diff)
    {
        _diff = diff;
        Title = "GPT Workstation — изменения файлов";
        Width = 1050;
        Height = 760;
        MinWidth = 720;
        MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "System.window.background");
        SetResourceReference(ForegroundProperty, "System.text.primary");

        var root = new DockPanel { Margin = new Thickness(12) };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0)
        };

        var copy = new Button { Content = "Копировать diff", MinWidth = 120 };
        copy.Click += (_, _) =>
        {
            Clipboard.SetText(_diff);
            MessageBox.Show(this, "Diff скопирован.", "GPT Workstation",
                MessageBoxButton.OK, MessageBoxImage.Information);
        };
        var close = new Button { Content = "Закрыть", MinWidth = 90, IsCancel = true };
        buttons.Children.Add(copy);
        buttons.Children.Add(close);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        var text = new TextBox
        {
            Text = diff,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Consolas"),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        text.SetResourceReference(TextBox.BackgroundProperty, "Workspace.list.background");
        text.SetResourceReference(TextBox.ForegroundProperty, "Workspace.text.primary");
        text.SetResourceReference(TextBox.BorderBrushProperty, "System.border");
        root.Children.Add(text);
        Content = root;
    }
}
