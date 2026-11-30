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
    private static UIElement? _selectedElement;
    private static double _previousOpacity = 1;

    public static void Highlight(UIElement element)
    {
        ClearHighlight();
        _selectedElement = element;
        _previousOpacity = element.Opacity;
        element.Opacity = 0.65;
    }

    public static void HighlightObject(DependencyObject root, string objectId)
    {
        var descriptor = WorkspaceObjectRegistry.Find(objectId);
        if (descriptor is null)
            return;

        Canvas? canvas = FindTaggedCanvases(root).FirstOrDefault(x =>
            x.Tag is string tag && descriptor.VisualTags.Contains(tag, StringComparer.Ordinal));
        if (canvas is not null)
            Highlight(canvas);
    }

    public static void ClearHighlight()
    {
        if (_selectedElement is not null)
            _selectedElement.Opacity = _previousOpacity;
        _selectedElement = null;
        _previousOpacity = 1;
    }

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

        foreach (TextBlock textBlock in FindTaggedTextBlocks(root))
        {
            if (textBlock.Tag is not string id ||
                !settings.Texts.TryGetValue(id, out WorkspaceTextSettings? textSettings))
                continue;

            if (textSettings.Text is not null)
                textBlock.Text = textSettings.Text;
            if (textSettings.FontSize.HasValue)
                textBlock.FontSize = textSettings.FontSize.Value;
            if (!string.IsNullOrWhiteSpace(textSettings.FontFamily))
                textBlock.FontFamily = new FontFamily(textSettings.FontFamily);
            if (!string.IsNullOrWhiteSpace(textSettings.ForegroundPaletteKey))
                textBlock.SetResourceReference(TextBlock.ForegroundProperty,
                    "Workspace." + textSettings.ForegroundPaletteKey);
            if (!string.IsNullOrWhiteSpace(textSettings.BackgroundPaletteKey))
                textBlock.SetResourceReference(TextBlock.BackgroundProperty,
                    "Workspace." + textSettings.BackgroundPaletteKey);
            if (textSettings.IsVisible.HasValue)
                textBlock.Visibility = textSettings.IsVisible.Value ? Visibility.Visible : Visibility.Collapsed;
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

    public static TextBlock? FindTextBlock(DependencyObject? source)
    {
        DependencyObject? current = source;
        while (current is not null)
        {
            if (current is TextBlock textBlock && textBlock.Tag is string tag &&
                tag.StartsWith("workspace-text:", StringComparison.Ordinal))
                return textBlock;
            current = GetParent(current);
        }
        return null;
    }

    private static IEnumerable<Canvas> FindTaggedCanvases(DependencyObject root)
    {
        if (root is Canvas canvas && canvas.Tag is string tag &&
            tag.StartsWith("workspace:", StringComparison.Ordinal))
            yield return canvas;

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            foreach (Canvas child in FindTaggedCanvases(VisualTreeHelper.GetChild(root, i)))
                yield return child;
        }
    }

    private static IEnumerable<TextBlock> FindTaggedTextBlocks(DependencyObject root)
    {
        if (root is TextBlock textBlock && textBlock.Tag is string tag &&
            tag.StartsWith("workspace-text:", StringComparison.Ordinal))
            yield return textBlock;

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            foreach (TextBlock child in FindTaggedTextBlocks(VisualTreeHelper.GetChild(root, i)))
                yield return child;
        }
    }

    private static DependencyObject? GetParent(DependencyObject current) =>
        current is Visual or Visual3D
            ? VisualTreeHelper.GetParent(current)
            : LogicalTreeHelper.GetParent(current);
}
