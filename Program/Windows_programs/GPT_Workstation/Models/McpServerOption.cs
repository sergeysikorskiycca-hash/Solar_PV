namespace GPTWorkstation.Models;

public sealed class McpServerOption
{
    public string Name { get; init; } = "";
    public string AuthStatus { get; init; } = "unknown";
    public string RuntimeStatus { get; init; } = "unknown";
    public string DisplayName => $"{Name} — {AuthStatus} · {RuntimeStatus}";
}
