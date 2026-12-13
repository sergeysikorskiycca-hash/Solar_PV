using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace GPTWorkstation.Models;

public sealed class ChatMessage : INotifyPropertyChanged
{
    private string _text;

    public ChatMessage(string role, string text)
    {
        Role = role;
        _text = text;
        CreatedAt = DateTime.Now;
    }

    public string Role { get; }
    public string Header => Role switch
    {
        "user" => "Вы",
        "assistant" => "GPT",
        "system" => "Система",
        _ => Role
    };
    public DateTime CreatedAt { get; }

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value) return;
            _text = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
