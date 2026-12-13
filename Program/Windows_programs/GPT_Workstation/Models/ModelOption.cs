namespace GPTWorkstation.Models;

public sealed class ModelOption
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string DefaultEffort { get; init; } = "medium";
    public IReadOnlyList<string> Efforts { get; init; } = Array.Empty<string>();
    public bool IsDefault { get; init; }

    public override string ToString() => Name;
}
