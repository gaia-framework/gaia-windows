using System;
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

    private StackPanel Chart(AnswerNode node)
    {
        var chart = Stack(8);
        var plot = new Canvas { Width = node.Kind == "pie" ? 180 : 384, Height = 180 };
        var frame = new Viewbox { Child = plot, MaxHeight = 192, Stretch = Stretch.Uniform };
        var note = Text("", 13);
        var caption = Text("", 13);
        chart.Children.Add(caption);
        var legend = Row();
        var detail = Text("", 14, true);
        chart.Children.Add(frame);
        chart.Children.Add(note);
        chart.Children.Add(legend);
        chart.Children.Add(detail);
        int selected = -1;
        var current = node;

        void Draw()
        {
            plot.Children.Clear();
            caption.Visibility = Show(current.Value.Length > 16);
            caption.Text = current.Value;
            var amounts = current.Items.Select(i => TryNumber(i.Value, out double value) ? value : double.NaN).ToArray();
            bool pie = node.Kind == "pie";
            bool valid = amounts.All(double.IsFinite) && (!pie || amounts.All(v => v >= 0) && amounts.Any(v => v > 0));
            note.Text = valid ? "" : "Chart unavailable for these values.";
            frame.Visibility = Show(valid);
            note.Visibility = Show(!valid);
            detail.Visibility = Show(selected >= 0);
            var scale = Math.Max(amounts.Max(Math.Abs), double.Epsilon);
            var values = amounts.Select(v => v / scale).ToArray();
            double peak = Math.Max(0, values.Max());
            double floor = Math.Min(0, values.Min());
            double total = values.Sum();
            double angle = -Math.PI / 2;
            double step = 360.0 / amounts.Length;
            double Y(double amount) => 12 + (peak - amount) * 152 / Math.Max(double.Epsilon, peak - floor);
            Point PointAt(int i) => new(12 + (i + 0.5) * step, Y(values[i]));

            if (valid && !pie)
            {
                plot.Children.Add(new Line { X1 = 8, X2 = 376, Y1 = Y(0), Y2 = Y(0), Stroke = new SolidColorBrush(Colors.Gray) });
                if (node.Kind == "line")
                {
                    var path = new Polyline { Stroke = new SolidColorBrush(Palette[0]), StrokeThickness = 2.5 };
                    for (int i = 0; i < values.Length; i++) path.Points.Add(PointAt(i));
                    plot.Children.Add(path);
                }
            }

            for (int i = 0; i < values.Length; i++)
            {
                int index = i;
                var item = current.Items[i];
                var color = new SolidColorBrush(Palette[i % Palette.Length]);
                string unit = current.Value.Length is > 0 and <= 16 ? current.Value : "";
                var label = Join(item.Label, $"{item.Value} {unit}".Trim());
                if (pie && valid) label += $" ({values[i] / total:P1})";
                var legendItem = (Button)legend.Children[i];
                legendItem.Content = Text(label, 13, selected == i);
                legendItem.BorderBrush = color;
                legendItem.BorderThickness = new Thickness(4, 1, 1, 1);
                if (selected == i) detail.Text = Join(label, item.Detail);
                if (!valid) continue;
                Shape mark;
                if (pie)
                {
                    if (values[i] <= 0) continue;
                    var sweep = 2 * Math.PI * values[i] / total;
                    var sector = new Polygon { Fill = color };
                    Point Arc(double a, double radius) => new(90 + radius * Math.Cos(a), 90 + radius * Math.Sin(a));
                    int steps = Math.Max(2, (int)Math.Ceiling(70 * sweep));
                    for (int p = 0; p <= steps; p++) sector.Points.Add(Arc(angle + p * sweep / steps, selected == i ? 90 : 84));
                    for (int p = steps; p >= 0; p--) sector.Points.Add(Arc(angle + p * sweep / steps, 50));
                    mark = sector;
                    angle += sweep;
                }
                else if (node.Kind == "bars")
                {
                    mark = new Rectangle { Fill = color, Width = step * .76, Height = Math.Abs(Y(0) - Y(values[i])), RadiusX = 3, RadiusY = 3 };
                    Canvas.SetLeft(mark, PointAt(i).X - mark.Width / 2);
                    Canvas.SetTop(mark, Math.Min(Y(0), Y(values[i])));
                }
                else
                {
                    double size = selected == i ? 16 : 10;
                    mark = new Ellipse { Fill = color, Width = size, Height = size };
                    Canvas.SetLeft(mark, PointAt(i).X - size / 2);
                    Canvas.SetTop(mark, Y(values[i]) - size / 2);
                }

                mark.Opacity = selected == -1 || selected == i ? 1 : .55;
                ToolTipService.SetToolTip(mark, label);
                mark.Tapped += (_, _) => Pick(index);
                plot.Children.Add(mark);
            }
        }

        void Pick(int index)
        {
            selected = selected == index ? -1 : index;
            Draw();
        }

        for (int i = 0; i < node.Items.Length; i++)
        {
            int index = i;
            legend.Children.Add(Button("", () => Pick(index)));
        }

        Watch(node, n =>
        {
            current = n;
            Draw();
        });
        return chart;
    }

    private StackPanel Steps(AnswerNode node)
    {
        var stack = Stack();
        for (int i = 0; i < node.Items.Length; i++)
        {
            int index = i;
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
                if (details.Children.Count > 1) details.Children.RemoveAt(1);
                var target = n.Kind != "diagram" ? -1 : item.Value.Trim().Length == 0 ? index + 1 :
                    Array.FindIndex(n.Items, i => i.Label == item.Value.Trim());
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
            stack.Children.Add(expander);
        }
        return stack;
    }

    private StackPanel Table(AnswerNode node)
    {
        var stack = Stack();
        var filter = new TextBox { PlaceholderText = "Filter rows", MaxLength = 180 };
        AutomationProperties.SetName(filter, "Filter rows");
        var grid = new Grid { RowSpacing = 7, ColumnSpacing = 10 };
        var current = node;
        int sort = -1;
        bool descending = false;

        void Draw()
        {
            grid.Children.Clear();
            grid.RowDefinitions.Clear();
            grid.ColumnDefinitions.Clear();
            var custom = (current.Value.Length == 0 && current.Label.Contains('|') ? current.Label : current.Value).Split('|');
            bool extended = custom.Length is > 3 and <= 8 && current.Items.All(i => i.Detail.Split('|').Length == custom.Length - 2);
            int width = extended ? custom.Length : custom.Length >= 3 || current.Items.Any(i => i.Detail.Length > 0) ? 3 : 2;
            string[] defaults = ["Item", "Value", "Details"];
            var rows = current.Items.Select(i => extended ? new[] { i.Label, i.Value }.Concat(i.Detail.Split('|')).ToArray()
                : [i.Label, i.Value, i.Detail]).Where(row => row.Any(cell =>
                    cell.Contains(filter.Text.Trim(), StringComparison.CurrentCultureIgnoreCase))).ToList();
            if (sort >= width) sort = -1;
            if (sort >= 0)
            {
                rows.Sort((a, b) => (descending ? -1 : 1) *
                    (TryNumber(a[sort], out double x) && TryNumber(b[sort], out double y) ? x.CompareTo(y)
                        : StringComparer.CurrentCultureIgnoreCase.Compare(a[sort], b[sort])));
            }

            for (int r = 0; r <= rows.Count; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int c = 0; c < width; c++)
            {
                int column = c;
                grid.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 90, MaxWidth = 280 });
                var label = c < custom.Length && custom[c].Length > 0 ? custom[c] : defaults[Math.Min(c, 2)];
                var header = Button(label + (sort != c ? "" : descending ? " ↓" : " ↑"), () =>
                {
                    descending = sort == column && !descending;
                    sort = column;
                    Draw();
                });
                Grid.SetColumn(header, c);
                grid.Children.Add(header);
                for (int r = 0; r < rows.Count; r++)
                {
                    var cell = Text(rows[r][c], 14, c == 0);
                    Grid.SetRow(cell, r + 1);
                    Grid.SetColumn(cell, c);
                    grid.Children.Add(cell);
                }
            }
        }

        Watch(node, n =>
        {
            current = n;
            Draw();
        });
        filter.TextChanged += (_, _) => Draw();
        stack.Children.Add(filter);
        stack.Children.Add(new ScrollViewer
        {
            Content = grid, HorizontalScrollMode = ScrollMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        });
        return stack;
    }
}
