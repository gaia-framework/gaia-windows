using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using Windows.Foundation;

namespace GaiaDesktop.WinUI.Controls;

/// <summary>Reports a stable height for a bounded set of variable-height Markdown blocks.</summary>
internal sealed partial class MarkdownColumnLayout : NonVirtualizingLayout
{
    protected override Size MeasureOverride(NonVirtualizingLayoutContext context, Size availableSize)
    {
        double width = 0, height = 0;
        var constraint = new Size(availableSize.Width, double.PositiveInfinity);
        foreach (var child in context.Children)
        {
            child.Measure(constraint);
            width = Math.Max(width, child.DesiredSize.Width);
            height += child.DesiredSize.Height;
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(NonVirtualizingLayoutContext context, Size finalSize)
    {
        double y = 0;
        foreach (var child in context.Children)
        {
            var height = child.DesiredSize.Height;
            child.Arrange(new Rect(0, y, finalSize.Width, height));
            y += height;
        }
        return finalSize;
    }
}

// Each MarkdownRenderer owns its own layout. Retain the measured height of
// each block as it leaves the viewport. Re-estimating the entire document
// from just the visible blocks can alternate between two viewport sizes
// forever when nested inside a virtualized chat timeline.
internal sealed partial class VirtualMarkdownColumnLayout : VirtualizingLayout
{
    private readonly MarkdownBlockOffsets offsets = new();
    private readonly List<(UIElement Element, double Top)> rows = [];
    private double measuredWidth = double.NaN;

    protected override Size MeasureOverride(VirtualizingLayoutContext context, Size availableSize)
    {
        rows.Clear();
        var count = context.ItemCount;
        // Ignore subpixel layout noise, but measure cumulative changes against the last reset.
        var widthChanged = double.IsNaN(measuredWidth) || Math.Abs(measuredWidth - availableSize.Width) > 0.01;
        offsets.Prepare(count, widthChanged);
        if (widthChanged) measuredWidth = availableSize.Width;
        if (count == 0) return new Size();

        var viewport = context.RealizationRect;
        var first = offsets.IndexAt(viewport.Top);
        var y = offsets[first];
        var constraint = new Size(measuredWidth, double.PositiveInfinity);
        double width = 0;
        var i = first;
        while (i < count && (i == first || y < viewport.Bottom))
        {
            var child = context.GetOrCreateElementAt(i);
            child.Measure(constraint);
            rows.Add((child, y));
            offsets[i] = y;
            width = Math.Max(width, child.DesiredSize.Width);
            y += child.DesiredSize.Height;
            i++;
        }
        offsets.Finish(i, y);
        return new Size(width, offsets[count]);
    }

    protected override Size ArrangeOverride(VirtualizingLayoutContext context, Size finalSize)
    {
        foreach (var (element, top) in rows)
            element.Arrange(new Rect(0, top, finalSize.Width, element.DesiredSize.Height));
        return finalSize;
    }

    protected override void UninitializeForContextCore(VirtualizingLayoutContext context) => rows.Clear();
}
