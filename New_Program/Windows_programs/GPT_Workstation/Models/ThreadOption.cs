namespace GPTWorkstation.Models;

public sealed class ThreadOption
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Preview { get; init; } = "";
    public long UpdatedAt { get; init; }
    public override string ToString() => Title;
}
