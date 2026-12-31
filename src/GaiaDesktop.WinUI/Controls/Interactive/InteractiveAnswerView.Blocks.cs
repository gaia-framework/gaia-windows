using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GaiaDesktop.Shared.Models.Chat.Interactive;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace GaiaDesktop.WinUI.Controls;

public sealed partial class InteractiveAnswerView
{
    private const string ProgressKind = "progress";

    private StackPanel Layout(AnswerNode node)
    {
        var root = Stack(10);
        if (node.Value.Length > 0 && (!int.TryParse(node.Value, out _) || node.Kind is "card" or "accordion"))
        {
            var note = Text("");
            Watch(node, n => note.Text = n.Value);
            root.Children.Add(note);
        }

        var sections = Document.Nodes.Where(n => n.Parent == node.Id).ToList();
        if (sections.Count == 0)
        {
            sections.AddRange(node.Items.Select(i => new AnswerNode("", "", "text", i.Label, Join(i.Value, i.Detail), [])));
        }

        if (node.Kind == "tabs" && sections.Count > 0)
            AddTabs(root, sections);
        else if (node.Kind is "row" or "grid" && sections.Count > 1)
            root.Children.Add(SectionGrid(node, sections));
        else
            AddSections(root, sections, node.Kind == "accordion");

        return root;
    }

    private void AddTabs(StackPanel root, List<AnswerNode> sections)
    {
        var tabs = Row();
        var content = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var controls = new List<RadioButton>();
        var pages = sections.Select(Render).ToArray();
        var group = Guid.NewGuid().ToString();
        for (int i = 0; i < pages.Length; i++)
        {
            int index = i;
            var tab = new RadioButton { GroupName = group };
            Watch(sections[i], section =>
            {
                var label = section.Label.Length > 0 ? section.Label : $"Section {index + 1}";
                tab.Content = Text(label);
                AutomationProperties.SetName(tab, label);
            });
            tab.Checked += (_, _) => content.Content = pages[index];
            controls.Add(tab);
            tabs.Children.Add(tab);
        }

        controls[0].IsChecked = true;
        root.Children.Add(tabs);
        root.Children.Add(content);
    }

    private Grid SectionGrid(AnswerNode node, List<AnswerNode> sections)
    {
        var grid = new Grid { RowSpacing = 10, ColumnSpacing = 10 };
        foreach (var section in sections)
            grid.Children.Add(Render(section));

        int columns;
        if (int.TryParse(node.Value, out var requested))
            columns = Math.Clamp(requested, 1, 4);
        else if (node.Kind == "row")
            columns = Math.Min(sections.Count, 4);
        else
            columns = 2;

        ArrangeColumns(grid, columns);
        grid.SizeChanged += (_, e) => ArrangeColumns(grid, Math.Clamp((int)(e.NewSize.Width / 155), 1, columns));
        return grid;
    }

    private static void ArrangeColumns(Grid grid, int count)
    {
        if (grid.ColumnDefinitions.Count == count)
            return;

        grid.ColumnDefinitions.Clear();
        grid.RowDefinitions.Clear();
        for (int i = 0; i < count; i++)
            grid.ColumnDefinitions.Add(new ColumnDefinition());

        for (int i = 0; i < grid.Children.Count; i++)
        {
            if (i % count == 0)
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid.SetRow((FrameworkElement)grid.Children[i], i / count);
            Grid.SetColumn((FrameworkElement)grid.Children[i], i % count);
        }
    }

    private void AddSections(StackPanel root, List<AnswerNode> sections, bool accordion)
    {
        foreach (var section in sections)
        {
            var child = Render(section);
            if (accordion)
            {
                var expander = new Expander { Content = child, HorizontalAlignment = HorizontalAlignment.Stretch };
                Watch(section, n => expander.Header = Text(n.Label.Length > 0 ? n.Label : "Details", 14, true));
                root.Children.Add(expander);
            }
            else
                root.Children.Add(child);
        }
    }

    private StackPanel Control(AnswerNode node)
    {
        var panel = Stack();
        string name = node.Label.Length == 0 ? node.Kind : node.Label;
        switch (node.Kind)
        {
            case "slider":
                var range = node.Slider;
                var slider = new Slider
                {
                    Minimum = range[1], Maximum = range[2], StepFrequency = range[3], Value = range[0],
                    SnapsTo = SliderSnapsTo.StepValues, MinWidth = 100
                };
                AutomationProperties.SetName(slider, name);
                var value = Text("", 18, true);
                slider.ValueChanged += (_, e) => Edit(node, AnswerChoices.SliderText(Math.Round(e.NewValue, 12)));
                Watch(node, n =>
                {
                    value.Text = n.Value;
                    if (double.TryParse(n.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) slider.Value = d;
                });
                panel.Children.Add(value);
                panel.Children.Add(slider);
                break;
            case "date":
                var date = new CalendarDatePicker();
                AutomationProperties.SetName(date, name);
                if (DateTime.TryParseExact(Model.Inputs.GetValueOrDefault(node.Id, node.Value), "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime initial)) date.Date = initial;
                date.DateChanged += (_, e) => Edit(node, e.NewDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "");
                panel.Children.Add(date);
                break;
            case "input":
                var input = new TextBox { MaxLength = 180, Text = Model.Inputs.GetValueOrDefault(node.Id, node.Value) };
                AutomationProperties.SetName(input, name);
                input.TextChanged += (_, _) => Edit(node, input.Text);
                panel.Children.Add(input);
                break;
            case "checkbox":
                var check = new CheckBox();
                check.Click += (_, _) => Edit(node, check.IsChecked == true ? "true" : "false");
                Watch(node, n =>
                {
                    var label = n.Label.Length == 0 ? "Check option" : n.Label;
                    check.Content = Text(label);
                    AutomationProperties.SetName(check, label);
                    check.IsChecked = n.Value == "true";
                });
                panel.Children.Add(check);
                break;
            case "select":
                var select = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
                AutomationProperties.SetName(select, name);
                Watch(node, n =>
                {
                    select.ItemsSource = n.Items.Select(OptionText).ToList();
                    select.SelectedIndex = Array.FindIndex(n.Items, i => i.Value == n.Value);
                });
                select.SelectionChanged += (_, _) =>
                {
                    if (select.SelectedIndex >= 0) Edit(node, node.Items[select.SelectedIndex].Value);
                };
                panel.Children.Add(select);
                break;
            case "options":
                var group = Guid.NewGuid().ToString();
                for (int i = 0; i < node.Items.Length; i++)
                {
                    int index = i;
                    var option = new RadioButton { GroupName = group };
                    option.Click += (_, _) => Edit(node, node.Items[index].Value);
                    Watch(node, n =>
                    {
                        var item = n.Items[index];
                        var label = OptionText(item);
                        option.Content = Text(label);
                        AutomationProperties.SetName(option, Join(n.Label, label));
                        option.IsChecked = n.Items[index].Value == n.Value;
                    });
                    panel.Children.Add(option);
                }
                break;
            case "checklist":
                var progress = Feedback();
                var completion = new ProgressBar { Maximum = node.Items.Length };
                AutomationProperties.SetName(completion, Join(name, "Progress"));
                var clear = Button("Clear checklist", () => Edit(node, new string('0', node.Items.Length)));
                var buttons = new List<CheckBox>();
                panel.Children.Add(progress);
                panel.Children.Add(completion);
                for (int i = 0; i < node.Items.Length; i++)
                {
                    var button = new CheckBox();
                    button.Click += (_, _) => Edit(node, new string(buttons.Select(c => c.IsChecked == true ? '1' : '0').ToArray()));
                    buttons.Add(button);
                    panel.Children.Add(button);
                }

                refresh.Add(values =>
                {
                    var resolved = values.Resolve(node);
                    var bits = Model.Inputs.GetValueOrDefault(node.Id, "");
                    var count = bits.Count(c => c == '1');
                    progress.Text = $"{count} of {buttons.Count} complete";
                    completion.Value = count;
                    clear.IsEnabled = count != 0;
                    for (int i = 0; i < buttons.Count; i++)
                    {
                        var item = resolved.Items[i];
                        var content = Stack(2);
                        content.Children.Add(Text(item.Label, 14, true));
                        if (item.Detail.Length > 0) content.Children.Add(Text(item.Detail, 13));
                        buttons[i].Content = content;
                        AutomationProperties.SetName(buttons[i], Join(item.Label, item.Detail));
                        buttons[i].IsChecked = bits.Length > i && bits[i] == '1';
                    }
                });
                panel.Children.Add(clear);
                break;
        }

        return panel;
    }

    private UIElement Display(AnswerNode node)
    {
        if (node.Kind == "divider")
            return new Border { Height = 1, Background = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"] };

        var root = Stack();
        var value = Text("", node.Kind switch { "metric" or ProgressKind => 24, "heading" => 18, _ => 14 },
            node.Kind is "metric" or ProgressKind or "heading");
        var progress = new ProgressBar { Maximum = 100 };
        root.Children.Add(value);
        if (node.Kind == ProgressKind)
            root.Children.Add(progress);

        Watch(node, n => UpdateDisplay(n, value, progress));
        return node.Kind == "badge" ? Card(root) : root;
    }

    private static void UpdateDisplay(AnswerNode node, TextBlock value, ProgressBar progress)
    {
        var body = string.Join("\n", new[] { node.Value }.Concat(node.Items.Select(ItemText)).Where(t => t.Length != 0));
        if (node.Kind == "markdown")
        {
            FormatMarkdown(value, body.Replace("\\n", "\n", StringComparison.Ordinal));
            return;
        }

        value.Text = node.Kind switch
        {
            "badge" => Join(node.Label, body),
            "icon" => Join(IconGlyph(node.Value), node.Label),
            _ => body
        };
        if (node.Kind != ProgressKind)
            return;

        bool valid = TryNumber(body, out double amount);
        progress.Visibility = Show(valid);
        if (!valid)
            return;

        progress.Value = Math.Clamp(amount, 0, 100);
        value.Text += "%";
    }

    private static string IconGlyph(string value) => value.ToLowerInvariant() switch
    {
        "star" => "★", "check" => "✓", "heart" => "♥", "music" => "♫", "sun" => "☀",
        "clock" => "◷", "trending-up" => "↗", "calendar" => "▦", "zap" => "⚡", _ => "ⓘ"
    };

    // Render only text and emphasis. Links, raw HTML, images and embedded media never create active elements.
    private static void FormatMarkdown(TextBlock text, string source)
    {
        text.Inlines.Clear();
        foreach (var block in Markdown.Parse(source).Descendants<LeafBlock>())
        {
            if (block.Inline == null)
                continue;

            if (text.Inlines.Count > 0)
                text.Inlines.Add(new LineBreak());
            if (block.Parent is ListItemBlock)
                text.Inlines.Add(new Run { Text = "• " });

            foreach (var token in block.Inline.Descendants())
            {
                if (MarkdownRun(token, block is HeadingBlock) is { } run)
                    text.Inlines.Add(run);
            }
        }
    }

    private static Run? MarkdownRun(MarkdownObject token, bool heading)
    {
        var literal = token switch
        {
            LiteralInline content => content.Content.ToString(),
            CodeInline code => code.Content,
            LineBreakInline => "\n",
            _ => ""
        };
        if (literal.Length == 0)
            return null;

        var run = new Run { Text = literal };
        var emphasis = (token as Markdig.Syntax.Inlines.Inline)?.Parent as EmphasisInline;
        if (heading || emphasis?.DelimiterCount == 2)
            run.FontWeight = Microsoft.UI.Text.FontWeights.Bold;
        if (emphasis?.DelimiterCount == 1)
            run.FontStyle = Windows.UI.Text.FontStyle.Italic;
        if (token is CodeInline)
            run.FontFamily = new FontFamily("Consolas");

        return run;
    }

    private StackPanel Quiz(AnswerNode node)
    {
        var column = Stack(10);
        var question = Text("", 16, true);
        var description = Feedback();
        var count = Feedback();
        var buttons = Row();
        int index = 0;
        var current = node;
        var reveal = Button("Reveal answer", () => description.Visibility = Show(description.Visibility != Visibility.Visible));
        reveal.Click += (_, _) => reveal.Content = description.Visibility == Visibility.Visible ? "Hide answer" : "Reveal answer";
        var previous = Button("Previous", () => index--);
        var next = Button("Next", () => index++);
        void ShowCard()
        {
            var item = current.Items[index];
            count.Text = $"Card {index + 1} of {current.Items.Length}";
            question.Text = item.Label;
            description.Text = Join(item.Value == item.Detail ? "" : item.Value, item.Detail);
            description.Visibility = Visibility.Collapsed;
            reveal.Content = "Reveal answer";
            previous.IsEnabled = index > 0;
            next.IsEnabled = index < current.Items.Length - 1;
        }

        previous.Click += (_, _) => ShowCard();
        next.Click += (_, _) => ShowCard();
        buttons.Children.Add(reveal);
        buttons.Children.Add(previous);
        buttons.Children.Add(next);
        column.Children.Add(count);
        column.Children.Add(question);
        column.Children.Add(description);
        column.Children.Add(buttons);
        Watch(node, resolved =>
        {
            current = resolved;
            ShowCard();
        });
        return column;
    }
}
