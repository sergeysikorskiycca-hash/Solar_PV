namespace GPTWorkstation.Models;

public sealed class AppOption
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public bool IsAccessible { get; init; }
    public bool IsEnabled { get; init; }
    public string DisplayName => Name + " — " + (IsEnabled ? "включено" : "выключено");
}
