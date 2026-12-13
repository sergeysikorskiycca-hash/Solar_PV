using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;

namespace ExplorerTemplate.WorkspaceAdmin;

internal static class WorkspaceSceneController
{
    private static UIElement? _selectedElement;
    private static double _previousOpacity = 1;
    private static readonly Dictionary<TextBlock, Transform> OriginalTextTransforms = new();
    private static readonly Dictionary<Shape, Transform> OriginalShapeTransforms = new();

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

        foreach (WorkspaceSceneElement element in GetEditableElements(root))
        {
            if (settings.Elements.TryGetValue(element.Id, out WorkspaceElementLayout? layout))
                ApplyElementLayout(element.Element, layout);
        }
    }

    public static IReadOnlyList<WorkspaceSceneElement> GetEditableElements(DependencyObject root)
    {
        var result = new List<WorkspaceSceneElement>();
        var duplicateIds = new Dictionary<string, int>(StringComparer.Ordinal);
        var canvases = FindTaggedCanvases(root).ToArray();

        foreach (Canvas groupCanvas in canvases)
        {
            string? groupTag = groupCanvas.Tag as string;
            WorkspaceObjectDescriptor? group = WorkspaceObjectRegistry.All.FirstOrDefault(x =>
                x.VisualTags.Contains(groupTag ?? string.Empty, StringComparer.Ordinal));
            if (group is null)
                continue;

            var typeCounters = new Dictionary<string, int>(StringComparer.Ordinal);
            Collect(groupCanvas);
            
            void Collect(DependencyObject current)
            {
                int count = VisualTreeHelper.GetChildrenCount(current);
                for (int i = 0; i < count; i++)
                {
                    DependencyObject child = VisualTreeHelper.GetChild(current, i);
                    if (child is Shape shape && ReferenceEquals(FindObjectCanvas(shape), groupCanvas))
                    {
                        string type = GetShapeDisplayName(shape);
                        typeCounters.TryGetValue(type, out int ordinal);
                        ordinal++;
                        typeCounters[type] = ordinal;
                        string fingerprint = GetShapeFingerprint(shape);
                        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint)))
                            .ToLowerInvariant()[..20];
                        string baseId = $"element:{group.Id}:{hash}";
                        duplicateIds.TryGetValue(baseId, out int duplicateNumber);
                        duplicateNumber++;
                        duplicateIds[baseId] = duplicateNumber;
                        string id = duplicateNumber == 1 ? baseId : $"{baseId}:{duplicateNumber}";
                        result.Add(new WorkspaceSceneElement(
                            id,
                            group.Id,
                            $"{group.DisplayName} / {type} {ordinal:00}",
                            $"Отдельный графический элемент группы «{group.DisplayName}».",
                            shape));
                    }

                    Collect(child);
                }
            }
        }

        return result;
    }

    public static IReadOnlyList<WorkspaceTextSceneElement> GetEditableTextElements(DependencyObject root)
    {
        return FindTaggedTextBlocks(root)
            .Where(x => x.Tag is string tag && tag.StartsWith("workspace-text:", StringComparison.Ordinal))
            .Select(textBlock =>
            {
                string id = (string)textBlock.Tag!;
                string groupId = FindObjectId(textBlock) ?? "scene";
                WorkspaceObjectDescriptor group = WorkspaceObjectRegistry.Find(groupId)
                    ?? WorkspaceObjectRegistry.Find("scene")!;
                string label = string.IsNullOrWhiteSpace(textBlock.Text)
                    ? "Текстовый блок"
                    : textBlock.Text.Replace("\r", " ").Replace("\n", " ").Trim();
                if (label.Length > 28)
                    label = label[..28] + "…";
                return new WorkspaceTextSceneElement(
                    id,
                    groupId,
                    $"{group.DisplayName} / Текст: {label}",
                    textBlock);
            })
            .ToArray();
    }

    public static Size GetTextBaseSize(TextBlock textBlock)
    {
        double width = IsUsable(textBlock.RenderSize.Width) ? textBlock.RenderSize.Width :
            IsUsable(textBlock.ActualWidth) ? textBlock.ActualWidth : textBlock.Width;
        double height = IsUsable(textBlock.RenderSize.Height) ? textBlock.RenderSize.Height :
            IsUsable(textBlock.ActualHeight) ? textBlock.ActualHeight : textBlock.Height;
        return new Size(IsUsable(width) ? width : 1, IsUsable(height) ? height : 1);
    }

    public static WorkspaceSceneElement? FindEditableElement(DependencyObject? source, DependencyObject root)
    {
        DependencyObject? current = source;
        while (current is not null)
        {
            if (current is Shape shape)
                return GetEditableElements(root).FirstOrDefault(x => ReferenceEquals(x.Element, shape));
            if (current is Canvas canvas && canvas.Tag is string tag &&
                tag.StartsWith("workspace:", StringComparison.Ordinal))
                return null;
            current = GetParent(current);
        }
        return null;
    }

    public static void ApplyElementLayout(Shape shape, WorkspaceElementLayout layout)
    {
        shape.Visibility = layout.IsVisible ? Visibility.Visible : Visibility.Collapsed;
        if (!OriginalShapeTransforms.TryGetValue(shape, out Transform? originalTransform))
        {
            originalTransform = shape.RenderTransform;
            OriginalShapeTransforms[shape] = originalTransform;
        }

        var transform = new TransformGroup();
        if (!originalTransform.Value.IsIdentity)
            transform.Children.Add(originalTransform);
        transform.Children.Add(new ScaleTransform(layout.ScaleX, layout.ScaleY));
        transform.Children.Add(new TranslateTransform(layout.OffsetX, layout.OffsetY));
        shape.RenderTransformOrigin = new Point(0, 0);
        shape.RenderTransform = transform;
    }

    public static Size GetElementBaseSize(Shape shape)
    {
        double width = IsUsable(shape.RenderSize.Width) ? shape.RenderSize.Width :
            IsUsable(shape.DesiredSize.Width) ? shape.DesiredSize.Width : shape.Width;
        double height = IsUsable(shape.RenderSize.Height) ? shape.RenderSize.Height :
            IsUsable(shape.DesiredSize.Height) ? shape.DesiredSize.Height : shape.Height;
        return new Size(IsUsable(width) ? width : 1, IsUsable(height) ? height : 1);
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
        if (settings.Width.HasValue)
            textBlock.Width = settings.Width.Value;
        if (settings.Height.HasValue)
            textBlock.Height = settings.Height.Value;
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

    private static string GetShapeFingerprint(Shape shape)
    {
        static string Number(double value) => double.IsFinite(value)
            ? value.ToString("R", CultureInfo.InvariantCulture)
            : "auto";

        string bounds = $"{Number(Canvas.GetLeft(shape))}|{Number(Canvas.GetTop(shape))}|" +
                        $"{Number(shape.Width)}|{Number(shape.Height)}|{Number(shape.StrokeThickness)}";

        return shape switch
        {
            Rectangle rectangle => $"Rectangle|{bounds}|{Number(rectangle.RadiusX)}|{Number(rectangle.RadiusY)}",
            Ellipse => $"Ellipse|{bounds}",
            Line line => $"Line|{Number(line.X1)}|{Number(line.Y1)}|{Number(line.X2)}|{Number(line.Y2)}|{Number(line.StrokeThickness)}",
            System.Windows.Shapes.Path path => $"Path|{bounds}|{path.Data}",
            _ => $"{shape.GetType().FullName}|{bounds}"
        };
    }

    private static string GetShapeDisplayName(Shape shape) => shape switch
    {
        Rectangle => "Прямоугольник",
        Ellipse => "Эллипс",
        Line => "Линия",
        Path => "Контур",
        _ => "Элемент"
    };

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
