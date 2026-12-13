using System.Windows;
using System.Windows.Controls;

namespace GPTWorkstation;

public sealed class QuestionDialog : Window
{
    private readonly TextBox _answerBox;

    public QuestionDialog(string title, string question, IEnumerable<string> options)
    {
        Title = string.IsNullOrWhiteSpace(title) ? "Вопрос GPT" : title;
        Width = 560;
        Height = 410;
        MinWidth = 460;
        MinHeight = 320;
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "System.window.background");
        SetResourceReference(ForegroundProperty, "System.text.primary");

        var root = new DockPanel { Margin = new Thickness(18) };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0)
        };

        var cancel = new Button { Content = "Отмена", IsCancel = true, MinWidth = 90 };
        var accept = new Button { Content = "Ответить", IsDefault = true, MinWidth = 100 };
        accept.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(cancel);
        buttons.Children.Add(accept);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        var content = new StackPanel();
        content.Children.Add(new TextBlock
        {
            Text = question,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 12)
        });

        string[] optionLines = options.Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
        if (optionLines.Length > 0)
        {
            var optionPanel = new Border
            {
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 12)
            };
            optionPanel.SetResourceReference(Border.BorderBrushProperty, "System.border");
            var list = new StackPanel();
            foreach (string option in optionLines)
                list.Children.Add(new TextBlock
                {
                    Text = option,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 3, 0, 3)
                });
            optionPanel.Child = list;
            content.Children.Add(optionPanel);
        }

        content.Children.Add(new TextBlock
        {
            Text = optionLines.Length > 0
                ? "Введи вариант (точное название) либо свой ответ:"
                : "Введи ответ:",
            Margin = new Thickness(0, 0, 0, 5)
        });

        _answerBox = new TextBox
        {
            MinHeight = 90,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        content.Children.Add(_answerBox);

        root.Children.Add(new ScrollViewer
        {
            Content = content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        });
        Content = root;
        Loaded += (_, _) => _answerBox.Focus();
    }

    public string Answer => _answerBox.Text.Trim();
}
