using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace ExplorerTemplate.WorkspaceAdmin;

internal static class WorkspaceSceneController
{
    public static void Apply(DependencyObject root, WorkspaceAdminSettings settings)
    {
        var canvases = FindTaggedCanvases(root).ToArray();
        foreach (var descriptor in WorkspaceObjectRegistry.All)
        {
            settings.Objects.TryGetValue(descriptor.Id, out WorkspaceObjectLayout? layout);
            layout ??= new WorkspaceObjectLayout();

            foreach (Canvas canvas in canvases.Where(x =>
                         x.Tag is string tag && descriptor.VisualTags.Contains(tag, StringComparer.Ordinal)))
            {
                canvas.Visibility = layout.IsVisible ? Visibility.Visible : Visibility.Collapsed;
                var transform = new TransformGroup();
                transform.Children.Add(new ScaleTransform(layout.ScaleX, layout.ScaleY));
                transform.Children.Add(new TranslateTransform(layout.OffsetX, layout.OffsetY));
                canvas.RenderTransformOrigin = new Point(0, 0);
                canvas.RenderTransform = transform;
            }
        }
    }

    public static string? FindObjectId(DependencyObject? source)
    {
        DependencyObject? current = source;
        while (current is not null)
        {
            if (current is Canvas canvas && canvas.Tag is string tag &&
                tag.StartsWith("workspace:", StringComparison.Ordinal))
            {
                return WorkspaceObjectRegistry.All
                    .FirstOrDefault(x => x.VisualTags.Contains(tag, StringComparer.Ordinal))?.Id;
            }

            current = GetParent(current);
        }
        return null;
    }

    private static IEnumerable<Canvas> FindTaggedCanvases(DependencyObject root)
    {
        if (root is Canvas canvas && canvas.Tag is string tag &&
            tag.StartsWith("workspace:", StringComparison.Ordinal))
            yield return canvas;

        int count;
        try { count = VisualTreeHelper.GetChildrenCount(root); }
        catch (InvalidOperationException) { yield break; }

        for (int i = 0; i < count; i++)
        {
            foreach (Canvas child in FindTaggedCanvases(VisualTreeHelper.GetChild(root, i)))
                yield return child;
        }
    }

    private static DependencyObject? GetParent(DependencyObject current)
    {
        if (current is Visual or Visual3D)
            return VisualTreeHelper.GetParent(current);
        return LogicalTreeHelper.GetParent(current);
    }
}
