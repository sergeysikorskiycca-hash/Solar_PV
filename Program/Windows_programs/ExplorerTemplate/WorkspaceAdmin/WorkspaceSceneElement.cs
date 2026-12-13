using System.Windows.Controls;
using System.Windows.Shapes;

namespace ExplorerTemplate.WorkspaceAdmin;

internal sealed record WorkspaceSceneElement(
    string Id,
    string GroupId,
    string DisplayName,
    string Description,
    Shape Element);

internal sealed record WorkspaceTextSceneElement(
    string Id,
    string GroupId,
    string DisplayName,
    TextBlock Element);

internal sealed record WorkspaceAdminEntry(
    string Id,
    string DisplayName,
    string Description,
    string GroupName,
    string PalettePrefix,
    bool IsGroup,
    WorkspaceSceneElement? SceneElement,
    WorkspaceTextSceneElement? TextElement);
