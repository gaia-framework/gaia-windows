using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GaiaDesktop.Shared.Models.Chat.Interactive;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace GaiaDesktop.WinUI.Controls;

public sealed partial class InteractiveAnswerView
{
    private static readonly Color[] Palette =
    [
        Color.FromArgb(255, 40, 122, 209), Color.FromArgb(255, 16, 159, 133), Color.FromArgb(255, 234, 146, 49),
        Color.FromArgb(255, 150, 101, 204), Color.FromArgb(255, 217, 88, 123), Color.FromArgb(255, 64, 168, 197)
    ];

    private static bool TryNumber(string text, out double number) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);

    private StackPanel Chart(AnswerNode node) => new AnswerChart(node).Build(this);

    private sealed class AnswerChart(AnswerNode node)
    {
        private readonly Canvas plot = new() { Width = node.Kind == "pie" ? 180 : 384, Height = 180 };
        private readonly Viewbox frame = new() { MaxHeight = 192, Stretch = Stretch.Uniform };
        private readonly TextBlock note = Text("", 13);
        private readonly TextBlock caption = Text("", 13);
        private readonly Panel legend = Row();
        private readonly TextBlock detail = Feedback();
        private int selected = -1;
        private AnswerNode current = node;

        public StackPanel Build(InteractiveAnswerView owner)
        {
            var chart = Stack(8);
            frame.Child = plot;
            chart.Children.Add(caption);
            chart.Children.Add(frame);
            chart.Children.Add(note);
            chart.Children.Add(legend);
            chart.Children.Add(detail);

            for (int i = 0; i < current.Items.Length; i++)
            {
                int index = i;
                legend.Children.Add(Button("", () => Pick(index)));
            }

            owner.Watch(current, n =>
            {
                current = n;
                Draw();
            });
            return chart;
        }

        private void Pick(int index)
        {
            selected = selected == index ? -1 : index;
            Draw();
        }

        private void Draw()
        {
            plot.Children.Clear();
            caption.Visibility = Show(current.Value.Length > 16);
            caption.Text = current.Value;
            var amounts = current.Items.Select(i => TryNumber(i.Value, out double value) ? value : double.NaN).ToArray();
            bool pie = current.Kind == "pie";
            bool valid = amounts.All(double.IsFinite) && (!pie || amounts.All(v => v >= 0) && amounts.Any(v => v > 0));
            note.Text = valid ? "" : "Chart unavailable for these values.";
            frame.Visibility = Show(valid);
            note.Visibility = Show(!valid);
            detail.Visibility = Show(selected >= 0);
            var scale = Math.Max(amounts.Max(Math.Abs), double.Epsilon);
            var values = amounts.Select(v => v / scale).ToArray();
            var scaleData = new ChartScale(values);
            if (valid && !pie) DrawAxes(scaleData);
            DrawMarks(values, scaleData, pie, valid);
        }

        private void DrawMarks(double[] values, ChartScale scaleData, bool pie, bool valid)
        {
            double angle = -Math.PI / 2;
            for (int i = 0; i < values.Length; i++)
            {
                var color = new SolidColorBrush(Palette[i % Palette.Length]);
                string label = UpdateLegend(i, color, pie && valid ? values[i] / scaleData.Total : null);
                if (!valid || (pie && values[i] <= 0)) continue;

                Shape mark = current.Kind switch
                {
                    "pie" => Sector(i, color, 2 * Math.PI * values[i] / scaleData.Total, ref angle),
                    "bars" => Bar(i, color, scaleData),
                    _ => Dot(i, color, scaleData)
                };
                int index = i;
                mark.Opacity = selected == -1 || selected == i ? 1 : .55;
                ToolTipService.SetToolTip(mark, label);
                mark.Tapped += (_, _) => Pick(index);
                plot.Children.Add(mark);
            }
        }

        private string UpdateLegend(int i, SolidColorBrush color, double? fraction)
        {
            var item = current.Items[i];
            string unit = current.Value.Length is > 0 and <= 16 ? current.Value : "";
            var label = Join(item.Label, $"{item.Value} {unit}".Trim());
            if (fraction.HasValue) label += $" ({fraction.Value:P1})";
            var legendItem = (Button)legend.Children[i];
            legendItem.Content = Text(label, 13, selected == i);
            AutomationProperties.SetName(legendItem, label);
            AutomationProperties.SetHelpText(legendItem, selected == i ? "Hide details" : "Show details");
            legendItem.BorderBrush = color;
            legendItem.BorderThickness = new Thickness(4, 1, 1, 1);
            if (selected == i) detail.Text = Join(label, item.Detail);
            return label;
        }

        private sealed class ChartScale(double[] values)
        {
            private readonly double peak = Math.Max(0, values.Max());
            private readonly double floor = Math.Min(0, values.Min());
            public double Total { get; } = values.Sum();
            public double Step { get; } = 360.0 / values.Length;
            public double Y(double amount) => 12 + (peak - amount) * 152 / Math.Max(double.Epsilon, peak - floor);
            public double YAt(int i) => Y(values[i]);
            public Point PointAt(int i) => new(12 + (i + 0.5) * Step, YAt(i));
        }

        private void DrawAxes(ChartScale scale)
        {
            plot.Children.Add(new Line { X1 = 8, X2 = 376, Y1 = scale.Y(0), Y2 = scale.Y(0), Stroke = new SolidColorBrush(Colors.Gray) });
            if (current.Kind == "line")
            {
                var path = new Polyline { Stroke = new SolidColorBrush(Palette[0]), StrokeThickness = 2.5 };
                for (int i = 0; i < current.Items.Length; i++) path.Points.Add(scale.PointAt(i));
                plot.Children.Add(path);
            }
        }

        private Polygon Sector(int i, SolidColorBrush color, double sweep, ref double angle)
        {
            var sector = new Polygon { Fill = color };
            static Point Arc(double a, double radius) => new(90 + radius * Math.Cos(a), 90 + radius * Math.Sin(a));
            int steps = Math.Max(2, (int)Math.Ceiling(70 * sweep));
            for (int p = 0; p <= steps; p++) sector.Points.Add(Arc(angle + p * sweep / steps, selected == i ? 90 : 84));
            for (int p = steps; p >= 0; p--) sector.Points.Add(Arc(angle + p * sweep / steps, 50));
            angle += sweep;
            return sector;
        }

        private static Rectangle Bar(int i, SolidColorBrush color, ChartScale scale)
        {
            var y = scale.YAt(i);
            var mark = new Rectangle
            {
                Fill = color, Width = scale.Step * .76, Height = Math.Abs(scale.Y(0) - y), RadiusX = 3, RadiusY = 3
            };
            Canvas.SetLeft(mark, scale.PointAt(i).X - mark.Width / 2);
            Canvas.SetTop(mark, Math.Min(scale.Y(0), y));
            return mark;
        }

        private Ellipse Dot(int i, SolidColorBrush color, ChartScale scale)
        {
            double size = selected == i ? 16 : 10;
            var mark = new Ellipse { Fill = color, Width = size, Height = size };
            var y = scale.YAt(i);
            Canvas.SetLeft(mark, scale.PointAt(i).X - size / 2);
            Canvas.SetTop(mark, y - size / 2);
            return mark;
        }
    }

    private StackPanel Steps(AnswerNode node)
    {
        var stack = Stack();
        for (int i = 0; i < node.Items.Length; i++)
            stack.Children.Add(Step(node, i, stack));

        return stack;
    }

    private Expander Step(AnswerNode node, int index, StackPanel stack)
    {
        var expander = new Expander { HorizontalAlignment = HorizontalAlignment.Stretch };
        var heading = Text("", 14, true);
        var body = Text("");
        expander.Header = heading;
        var details = Stack();
        details.Children.Add(body);
        expander.Content = details;

        Watch(node, n =>
        {
            var item = n.Items[index];
            heading.Text = Join($"{index + 1}. {item.Label}", node.Kind == "timeline" ? item.Value : "");
            if (details.Children.Count > 1)
                details.Children.RemoveAt(1);

            int target = StepTarget(n, index);
            bool linked = target >= 0 && target < n.Items.Length;
            body.Text = Join(item.Detail, !linked && n.Kind == "diagram" ? item.Value : "");
            if (linked)
            {
                details.Children.Add(Button("→ " + n.Items[target].Label, () =>
                {
                    var next = (Expander)stack.Children[target];
                    next.IsExpanded = true;
                    next.Focus(FocusState.Programmatic);
                    next.StartBringIntoView();
                }));
            }

            expander.IsEnabled = body.Text.Length > 0 || linked;
        });
        return expander;
    }

    private static int StepTarget(AnswerNode node, int index)
    {
        if (node.Kind != "diagram")
            return -1;

        var label = node.Items[index].Value.Trim();
        return label.Length == 0 ? index + 1 : Array.FindIndex(node.Items, item => item.Label == label);
    }

    private StackPanel Table(AnswerNode node) => new AnswerTable(node).Build(this);

    private sealed class AnswerTable(AnswerNode node)
    {
        private readonly TextBox filter = new() { PlaceholderText = "Filter rows", MaxLength = 180 };
        private readonly TextBlock results = Feedback();
        private readonly Grid grid = new() { RowSpacing = 7, ColumnSpacing = 10 };
        private AnswerNode current = node;
        private int sort = -1;
        private bool descending;

        public StackPanel Build(InteractiveAnswerView owner)
        {
            var stack = Stack();
            owner.Watch(current, n =>
            {
                current = n;
                AutomationProperties.SetName(filter, Join("Filter rows", n.Label.Contains('|') ? owner.Document.Title : n.Label));
                Draw();
            });
            filter.TextChanged += (_, _) => Draw();
            stack.Children.Add(filter);
            stack.Children.Add(results);
            var scroll = new ScrollViewer
            {
                Content = grid, HorizontalScrollMode = ScrollMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            scroll.SizeChanged += (_, args) => grid.Width = Math.Max(args.NewSize.Width, grid.ColumnDefinitions.Count * 100 - 10);
            stack.Children.Add(scroll);
            return stack;
        }

        private void Draw()
        {
            var custom = (current.Value.Length == 0 && current.Label.Contains('|') ? current.Label : current.Value).Split('|');
            bool extended = custom.Length is > 3 and <= 8 && current.Items.All(i => i.Detail.Split('|').Length == custom.Length - 2);
            int width;
            if (extended)
                width = custom.Length;
            else if (custom.Length >= 3 || current.Items.Any(i => i.Detail.Length > 0))
                width = 3;
            else
                width = 2;
            var rows = FilterRows(extended);
            if (sort >= width) sort = -1;
            if (sort >= 0) SortRows(rows);
            EnsureHeaders(width);
            var labels = UpdateHeaders(width, custom, rows.Count);
            DisplayRows(rows, labels);

            results.Text = rows.Count == 0 ? "No matching rows. Clear the filter to see all rows." :
                $"{rows.Count} of {current.Items.Length} rows";
            results.Visibility = Show(filter.Text.Trim().Length > 0);
        }

        private List<string[]> FilterRows(bool extended)
        {
            return current.Items.Select(i => extended ? new[] { i.Label, i.Value }.Concat(i.Detail.Split('|')).ToArray()
                : [i.Label, i.Value, i.Detail]).Where(row => row.Any(cell =>
                    cell.Contains(filter.Text.Trim(), StringComparison.CurrentCultureIgnoreCase))).ToList();
        }

        private void SortRows(List<string[]> rows)
        {
            bool numeric = rows.All(row => TryNumber(row[sort], out _));
            rows.Sort((a, b) =>
            {
                int order = numeric && TryNumber(a[sort], out double x) && TryNumber(b[sort], out double y)
                    ? x.CompareTo(y) : StringComparer.CurrentCultureIgnoreCase.Compare(a[sort], b[sort]);
                return descending ? -order : order;
            });
        }

        private void EnsureHeaders(int width)
        {
            // Keep the actual header buttons mounted so keyboard focus survives sorting.
            if (grid.ColumnDefinitions.Count != width)
            {
                grid.Children.Clear();
                grid.ColumnDefinitions.Clear();
                for (int c = 0; c < width; c++)
                {
                    int column = c;
                    grid.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 90, MaxWidth = 280 });
                    var header = Button("", () =>
                    {
                        descending = sort == column && !descending;
                        sort = column;
                        Draw();
                    });
                    Grid.SetColumn(header, c);
                    grid.Children.Add(header);
                }
            }
        }

        private string[] UpdateHeaders(int width, string[] custom, int rowCount)
        {
            string[] defaults = ["Item", "Value", "Details"];
            while (grid.Children.Count > width) grid.Children.RemoveAt(grid.Children.Count - 1);
            grid.RowDefinitions.Clear();
            for (int r = 0; r <= rowCount; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var labels = new string[width];
            for (int c = 0; c < width; c++)
            {
                var label = labels[c] = c < custom.Length && custom[c].Trim().Length > 0 ? custom[c].Trim() : defaults[Math.Min(c, 2)];
                var header = (Button)grid.Children[c];
                LabelHeader(header, label, c);
            }
            return labels;
        }

        private void LabelHeader(Button header, string label, int c)
        {
            var sortArrow = descending ? " ↓" : " ↑";
            header.Content = Text(label + (sort != c ? "" : sortArrow));
            var action = sort == c && !descending ? "Sort descending" : "Sort ascending";
            var sortDirection = descending ? "Sorted descending" : "Sorted ascending";
            AutomationProperties.SetName(header, Join(label, sort != c ? "" : sortDirection));
            AutomationProperties.SetHelpText(header, action);
            ToolTipService.SetToolTip(header, action);
        }

        private void DisplayRows(List<string[]> rows, string[] labels)
        {
            for (int r = 0; r < rows.Count; r++)
            {
                for (int c = 0; c < labels.Length; c++)
                {
                    var cell = Text(rows[r][c], 14, c == 0);
                    AutomationProperties.SetName(cell, Join(labels[c], rows[r][c]));
                    Grid.SetRow(cell, r + 1);
                    Grid.SetColumn(cell, c);
                    grid.Children.Add(cell);
                }
            }
        }
    }
}
