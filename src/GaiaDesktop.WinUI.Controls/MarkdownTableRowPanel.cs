using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace GaiaDesktop.WinUI.Controls;

/// <summary>Every virtualized row in a table band shares the natural widths measured for the whole table.</summary>
internal sealed class MarkdownColumnWidths(double[] preferred)
{
    // At most 12 columns per band. The ascending widths let us keep narrow
    // columns intact while evenly sharing the rest of a constrained row.
    private readonly double[] _ascending = preferred.Order().ToArray();
    internal int Count => preferred.Length;
    internal double NaturalWidth { get; } = preferred.Sum() + MarkdownWidthCalculator.CellSpacing * (preferred.Length - 1);

    internal double Fit(double availableWidth, double[] widths)
    {
        int count = widths.Length;
        double spacing = count <= 1 ? 0 : Math.Min(MarkdownWidthCalculator.CellSpacing, availableWidth / (2 * count - 1));
        Array.Copy(preferred, widths, count);
        if (availableWidth >= NaturalWidth)
        {
            return spacing;
        }

        double budget = availableWidth - spacing * (count - 1);
        for (int i = 0; i < count; i++)
        {
            double share = budget / (count - i);
            if (_ascending[i] <= share)
            {
                budget -= _ascending[i];
                continue;
            }
            for (int j = 0; j < count; j++)
            {
                widths[j] = Math.Min(preferred[j], share);
            }
            break;
        }
        return spacing;
    }
}

/// <summary>Fits a band's shared columns against the actual width supplied by the current layout pass.</summary>
internal sealed partial class MarkdownTableRowPanel(int count, MarkdownColumnWidths? initialColumns) : Panel
{
    private readonly double[] _widths = new double[count];
    private MarkdownColumnWidths? _columns = initialColumns;
    private double _availableWidth = double.NaN;
    private double _spacing;

    internal void SetColumns(MarkdownColumnWidths? columns)
    {
        if (!ReferenceEquals(_columns, columns))
        {
            _columns = columns;
            _availableWidth = double.NaN;
            InvalidateMeasure();
        }
    }

    private double FitColumns(double available)
    {
        double width = Math.Min(available, _columns?.NaturalWidth ?? available);
        if (width != _availableWidth)
        {
            if (_columns is not null)
            {
                _spacing = _columns.Fit(width, _widths);
            }
            else
            {
                _spacing = Math.Min(MarkdownWidthCalculator.CellSpacing, width / (2 * _widths.Length - 1));
                Array.Fill(_widths, (width - _spacing * (_widths.Length - 1)) / _widths.Length);
            }
            _availableWidth = width;
        }
        return width;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (_columns is null)
        {
            // Provisional equal columns match the previous native Grid until all
            // rows have been shaped, including when an unconstrained host shrink-wraps.
            double spacing = MarkdownWidthCalculator.CellSpacing * (_widths.Length - 1);
            double share = Math.Max(0, availableSize.Width - spacing) / _widths.Length;
            double widest = 0;
            for (int i = 0; i < _widths.Length; i++)
            {
                var cell = Children[i];
                cell.Measure(new Size(share, availableSize.Height));
                widest = Math.Max(widest, cell.DesiredSize.Width);
            }
            availableSize.Width = Math.Min(availableSize.Width, widest * _widths.Length + spacing);
        }

        double width = FitColumns(availableSize.Width);
        double height = 0;
        for (int i = 0; i < _widths.Length; i++)
        {
            var cell = Children[i];
            cell.Measure(new Size(_widths[i], availableSize.Height));
            height = Math.Max(height, cell.DesiredSize.Height);
        }
        var divider = Children[_widths.Length];
        divider.Measure(new Size(width, availableSize.Height));
        return new Size(width, Math.Max(height, divider.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double width = FitColumns(finalSize.Width);
        double x = 0;
        for (int i = 0; i < _widths.Length; i++)
        {
            Children[i].Arrange(new Rect(x, 0, _widths[i], finalSize.Height));
            x += _widths[i] + _spacing;
        }
        Children[_widths.Length].Arrange(new Rect(0, 0, width, finalSize.Height));
        return finalSize;
    }
}