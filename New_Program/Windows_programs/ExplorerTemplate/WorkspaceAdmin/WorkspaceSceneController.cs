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
    private static readonly Dictionary<TextBlock, Transform> OriginalTextTransforms = new();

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
                ApplyObjectLayout(canvas, layout);
        }

        foreach (TextBlock textBlock in FindTaggedTextBlocks(root))
        {
            if (textBlock.Tag is not string id)
                continue;

            settings.Texts.TryGetValue(id, out WorkspaceTextSettings? textSettings);
            ApplyTextLayout(textBlock, textSettings ?? new WorkspaceTextSettings());
        }
    }

    public static void ApplyObjectLayout(Canvas canvas, WorkspaceObjectLayout layout)
    {
        canvas.Visibility = layout.IsVisible ? Visibility.Visible : Visibility.Collapsed;
        var transform = new TransformGroup();
        transform.Children.Add(new ScaleTransform(layout.ScaleX, layout.ScaleY));
        transform.Children.Add(new TranslateTransform(layout.OffsetX, layout.OffsetY));
        canvas.RenderTransformOrigin = new Point(0, 0);
        canvas.RenderTransform = transform;
    }

    public static void ApplyTextLayout(TextBlock textBlock, WorkspaceTextSettings settings)
    {
        if (settings.Text is not null)
            textBlock.Text = settings.Text;
        if (settings.FontSize.HasValue)
            textBlock.FontSize = settings.FontSize.Value;
        if (!string.IsNullOrWhiteSpace(settings.FontFamily))
            textBlock.FontFamily = new FontFamily(settings.FontFamily);
        if (!string.IsNullOrWhiteSpace(settings.ForegroundPaletteKey))
            textBlock.SetResourceReference(TextBlock.ForegroundProperty,
                "Workspace." + settings.ForegroundPaletteKey);
        if (!string.IsNullOrWhiteSpace(settings.BackgroundPaletteKey))
            textBlock.SetResourceReference(TextBlock.BackgroundProperty,
                "Workspace." + settings.BackgroundPaletteKey);
        if (settings.IsVisible.HasValue)
            textBlock.Visibility = settings.IsVisible.Value ? Visibility.Visible : Visibility.Collapsed;

        if (!OriginalTextTransforms.TryGetValue(textBlock, out Transform? originalTransform))
        {
            originalTransform = textBlock.RenderTransform;
            OriginalTextTransforms[textBlock] = originalTransform;
        }

        if (Math.Abs(settings.OffsetX) < 0.0001 && Math.Abs(settings.OffsetY) < 0.0001)
        {
            textBlock.RenderTransform = originalTransform;
            return;
        }

        var transform = new TransformGroup();
        if (!originalTransform.Value.IsIdentity)
            transform.Children.Add(originalTransform);
        transform.Children.Add(new TranslateTransform(settings.OffsetX, settings.OffsetY));
        textBlock.RenderTransform = transform;
    }

    public static Size GetObjectBaseSize(DependencyObject root, string objectId)
    {
        var descriptor = WorkspaceObjectRegistry.Find(objectId);
        if (descriptor is null)
            return new Size(1, 1);

        Canvas? canvas = FindTaggedCanvases(root).FirstOrDefault(x =>
            x.Tag is string tag && descriptor.VisualTags.Contains(tag, StringComparer.Ordinal));
        if (canvas is null)
            return new Size(1, 1);

        Rect bounds = VisualTreeHelper.GetDescendantBounds(canvas);
        double width = IsUsable(canvas.Width) ? canvas.Width :
            IsUsable(canvas.ActualWidth) ? canvas.ActualWidth : bounds.Width;
        double height = IsUsable(canvas.Height) ? canvas.Height :
            IsUsable(canvas.ActualHeight) ? canvas.ActualHeight : bounds.Height;
        return new Size(IsUsable(width) ? width : 1, IsUsable(height) ? height : 1);
    }

    public static Canvas? FindObjectCanvas(DependencyObject? source)
    {
        DependencyObject? current = source;
        while (current is not null)
        {
            if (current is Canvas canvas && canvas.Tag is string tag &&
                tag.StartsWith("workspace:", StringComparison.Ordinal))
                return canvas;
            current = GetParent(current);
        }
        return null;
    }

    public static string? FindObjectId(DependencyObject? source)
    {
        Canvas? canvas = FindObjectCanvas(source);
        if (canvas?.Tag is not string tag)
            return null;

        return WorkspaceObjectRegistry.All
            .FirstOrDefault(x => x.VisualTags.Contains(tag, StringComparer.Ordinal))?.Id;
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

    private static bool IsUsable(double value) =>
        double.IsFinite(value) && value > 0;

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
