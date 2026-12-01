using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ExplorerTemplate.WorkspaceAdmin;

internal sealed record WorkspaceSceneElement(
    string Id,
    string GroupId,
    string DisplayName,
    string Description,
    Shape Element);

internal sealed record WorkspaceAdminEntry(
    string Id,
    string DisplayName,
    string Description,
    string PalettePrefix,
    bool IsGroup,
    WorkspaceSceneElement? SceneElement);
