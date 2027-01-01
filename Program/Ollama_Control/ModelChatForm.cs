using System.Drawing;

namespace OllamaControl;

internal sealed class ModelChatForm : Form
{
    private readonly OllamaServerManager manager;
    private readonly ServerProfile profile;
    private readonly List<(string Role, string Content)> history = new();
    private readonly TextBox conversation = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        WordWrap = true,
        BorderStyle = BorderStyle.FixedSingle
    };
    private readonly TextBox prompt = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        Height = 82,
        ScrollBars = ScrollBars.Vertical
    };
    private readonly Button send = new() { Text = "Отправить", AutoSize = true, Height = 36 };
    private readonly Label state = new() { AutoSize = true, Text = "Готов к работе", Padding = new Padding(8, 7, 0, 0) };

    public ModelChatForm(OllamaServerManager serverManager, ServerProfile serverProfile)
    {
        manager = serverManager;
        profile = serverProfile;
        Text = "Чат · " + profile.Name + " · " + profile.Model;
        Width = 900;
        Height = 680;
        MinimumSize = new Size(620, 440);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 9.5f);
        BackColor = Color.FromArgb(25, 28, 34);
        ForeColor = Color.FromArgb(232, 236, 242);
        conversation.BackColor = Color.FromArgb(20, 23, 29);
        conversation.ForeColor = ForeColor;
        prompt.BackColor = Color.FromArgb(35, 40, 49);
        prompt.ForeColor = ForeColor;
        send.BackColor = Color.FromArgb(54, 61, 73);
        send.ForeColor = ForeColor;
        send.FlatStyle = FlatStyle.Flat;
        send.FlatAppearance.BorderColor = Color.FromArgb(83, 94, 112);

        var header = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10) };
        header.Controls.Add(new Label
        {
            Text = "Сервер: " + profile.Name + " · Модель: " + profile.Model,
            AutoSize = true,
            Padding = new Padding(3, 7, 3, 0)
        });
        header.Controls.Add(state);

        var bottom = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            Padding = new Padding(10),
            ColumnCount = 2,
            RowCount = 1
        };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(prompt, 0, 0);
        bottom.Controls.Add(send, 1, 0);

        Controls.Add(conversation);
        Controls.Add(bottom);
        Controls.Add(header);
        send.Click += async (_, _) => await SendMessageAsync();
        prompt.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && e.Control)
            {
                e.SuppressKeyPress = true;
                await SendMessageAsync();
            }
        };
        Shown += (_, _) => prompt.Focus();
    }

    private async Task SendMessageAsync()
    {
        var text = prompt.Text.Trim();
        if (text.Length == 0 || !send.Enabled) return;

        prompt.Clear();
        history.Add(("user", text));
        Append("Вы", text);
        send.Enabled = false;
        state.Text = "Модель отвечает…";
        try
        {
            var answer = await manager.ChatAsync(profile, history);
            history.Add(("assistant", answer));
            Append(profile.Model, answer);
            state.Text = "Готово";
        }
        catch (Exception ex)
        {
            history.RemoveAt(history.Count - 1);
            Append("Ошибка", ex.Message);
            state.Text = "Ошибка запроса";
        }
        finally
        {
            send.Enabled = true;
            prompt.Focus();
        }
    }

    private void Append(string speaker, string text)
    {
        conversation.AppendText(speaker + ":" + Environment.NewLine + text +
            Environment.NewLine + Environment.NewLine);
        conversation.SelectionStart = conversation.TextLength;
        conversation.ScrollToCaret();
    }
}
