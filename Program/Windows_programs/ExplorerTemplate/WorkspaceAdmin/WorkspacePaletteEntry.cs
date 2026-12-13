using MediaBrush = System.Windows.Media.Brush;

namespace ExplorerTemplate.WorkspaceAdmin;

internal sealed record WorkspacePaletteEntry(
    string Key,
    string DisplayName,
    string Value,
    MediaBrush? PreviewBrush);
