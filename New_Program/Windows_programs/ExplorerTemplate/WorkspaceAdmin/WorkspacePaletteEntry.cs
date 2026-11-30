using System.Windows.Media;

namespace ExplorerTemplate.WorkspaceAdmin;

internal sealed record WorkspacePaletteEntry(
    string Key,
    string DisplayName,
    string Value,
    Brush PreviewBrush);
