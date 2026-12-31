using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.WinUI.Controls;
using GaiaDesktop.Shared.Models.Chat.Interactive;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace GaiaDesktop.WinUI.Controls;

public sealed partial class InteractiveAnswerView : UserControl
{
    private readonly List<Action<AnswerBindings>> refresh = [];
    private InteractiveAnswerViewModel? answer;
    private ChatPageViewModel? chat;
    private bool updating;

    private InteractiveAnswerViewModel Model => answer!;
    private AnswerDocument Document => Model.Document!;
    private bool Active => answer != null && chat?.CanOpenAnswer(answer) == true;

    public InteractiveAnswerView()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        DataContextChanged += (_, _) => Bind();
        Unloaded += (_, _) =>
        {
            chat = null;
            Disconnect();
        };
    }

    public void Connect(ChatPageViewModel page)
    {
        chat = page;
        Bind();
    }

    private void Disconnect()
    {
        if (answer != null) answer.PropertyChanged -= Changed;
        answer = null;
        refresh.Clear();
        Content = null;
    }

    private void Bind()
    {
        Disconnect();
        if (DataContext is not InteractiveAnswerViewModel vm || chat == null) return;
        answer = vm;
        if (vm.Document == null)
        {
            Content = Text(vm.Fallback, 13);
            return;
        }

        vm.PropertyChanged += Changed;
        try
        {
            Content = BuildContent(vm);
            Update();
        }
        catch
        {
            Fallback();
        }

        if (Active && chat.Interactive is { } session) _ = vm.LoadAsync(() => session.State);
    }

    private StackPanel BuildContent(InteractiveAnswerViewModel vm)
    {
        var root = Stack(12);
        root.Margin = new Thickness(0, 4, 0, 12);
        var title = Text(Document.Title, 20, true);
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
        root.Children.Add(title);
        root.Children.Add(RevisionLabel());

        var body = Stack(14);
        foreach (var node in Document.Nodes.Where(n => n.Parent.Length == 0)) body.Children.Add(Render(node));
        root.Children.Add(body);

        var plain = Text("");
        plain.IsTextSelectionEnabled = true;
        plain.Visibility = Visibility.Collapsed;
        root.Children.Add(plain);
        var actions = Row();
        var toggle = Button("Text view", () =>
        {
            body.Visibility = Show(body.Visibility != Visibility.Visible);
            plain.Visibility = Show(body.Visibility != Visibility.Visible);
            if (plain.Visibility == Visibility.Visible) plain.Text = TextView();
        });
        toggle.Click += (_, _) => toggle.Content = plain.Visibility == Visibility.Visible ? "Interactive view" : "Text view";
        actions.Children.Add(toggle);
        root.Children.Add(actions);
        AddChoiceActions(vm, actions, plain);
        return root;
    }

    private TextBlock RevisionLabel()
    {
        var revision = Text("", 13);
        refresh.Add(_ =>
        {
            if (Model.Newer != null)
                revision.Text = "Earlier version · A newer answer follows";
            else if (Model.Previous != null)
                revision.Text = $"Revision of {Model.Previous.Document?.Title}";
            else
                revision.Text = "";
            revision.Visibility = Show(revision.Text.Length > 0);
        });
        return revision;
    }

    private void AddChoiceActions(InteractiveAnswerViewModel vm, WrapPanel actions, TextBlock plain)
    {
        var status = Feedback();
        var retry = Button("Retry", () => _ = vm.RetryAsync());
        var reset = Button("Reset choices", vm.Reset);
        ToolTipService.SetToolTip(reset, "Restore the original controls and clear saved choices for this answer.");
        actions.Children.Add(reset);
        actions.Children.Add(retry);
        actions.Children.Add(status);
        refresh.Add(_ =>
        {
            if (plain.Visibility == Visibility.Visible) plain.Text = TextView();
            status.Text = vm.Status switch
            {
                "Save choices privately" => "Choices save automatically",
                "Saved" => "Saved privately",
                _ => vm.Status
            };
            status.Visibility = Show(status.Text.Length != 0);
            retry.Visibility = Show(vm.Status is "Couldn’t load choices." or "Couldn’t save choices." or "Choices changed elsewhere.");
            retry.Content = vm.Status == "Choices changed elsewhere." ? "Load latest" : "Retry";
            reset.Visibility = Show(vm.Status is "Saving…" or "Saved" or "Save choices privately");
            reset.IsEnabled = vm.HasChoices;
        });
    }

    private void Changed(object? sender, PropertyChangedEventArgs args)
    {
        if (ReferenceEquals(sender, answer)) Update();
    }

    private void Update()
    {
        if (updating || answer == null) return;
        updating = true;
        try
        {
            var values = new AnswerBindings(Document, Model.Inputs);
            foreach (var apply in refresh) apply(values);
        }
        catch
        {
            Fallback();
        }
        finally
        {
            updating = false;
        }
    }

    private void Fallback()
    {
        refresh.Clear();
        var text = Text(TextView());
        text.IsTextSelectionEnabled = true;
        Content = text;
    }

    private string TextView()
    {
        var values = new AnswerBindings(Document, Model.Inputs);
        return string.Join("\n\n", Document.Nodes.Select(values.Resolve).Select(NodeText));
    }

    private string NodeText(AnswerNode node)
    {
        if (node.Kind == "checklist")
        {
            var bits = Model.Inputs.GetValueOrDefault(node.Id, "");
            return string.Join("\n", new[] { node.Label }.Concat(node.Items.Select((item, i) =>
                (i < bits.Length && bits[i] == '1' ? "[x] " : "[ ] ") + Join(item.Label, item.Detail))));
        }

        if (node.Kind == "checkbox")
            return Join(node.Label, node.Value == "true" ? "Checked" : "Unchecked");

        if (node.Kind is "select" or "options")
            return string.Join("\n", new[] { node.Label }.Concat(node.Items.Select(item =>
                (item.Value == node.Value ? "Selected · " : "• ") + OptionText(item))));

        return string.Join("\n", new[] { Join(node.Label, node.Value) }.Concat(node.Items.Select(item => "• " + ItemText(item))));
    }

    private static string Join(params string[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
    private static string ItemText(AnswerItem item) => Join(item.Label, item.Value, item.Detail);
    private static string OptionText(AnswerItem item) =>
        item.Label.Contains(item.Value, StringComparison.CurrentCultureIgnoreCase)
            ? Join(item.Label, item.Detail) : ItemText(item);
    private static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    private static StackPanel Stack(double spacing = 6) => new() { Spacing = spacing };
    private static WrapPanel Row() => new() { HorizontalSpacing = 8, VerticalSpacing = 6 };

    private static TextBlock Text(string value, double size = 14, bool bold = false) => new()
    {
        Text = value, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
    };

    private static TextBlock Feedback(string message = "")
    {
        var feedback = Text(message, 13);
        AutomationProperties.SetLiveSetting(feedback, AutomationLiveSetting.Polite);
        feedback.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
        {
            if (feedback.IsLoaded && feedback.Text.Length > 0)
                FrameworkElementAutomationPeer.FromElement(feedback)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        });
        return feedback;
    }

    private static Button Button(string label, Action click)
    {
        var button = new Button { Content = label };
        button.Click += (_, _) => click();
        return button;
    }

    private static Border Card(UIElement content) => new()
    {
        Child = content, CornerRadius = new CornerRadius(9), Padding = new Thickness(12),
        Background = (Brush)Application.Current.Resources["CardBackgroundFillColorSecondaryBrush"],
        BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"], BorderThickness = new Thickness(1)
    };

    private void Watch(AnswerNode node, Action<AnswerNode> update)
    {
        AnswerNode? previous = null;
        refresh.Add(binding =>
        {
            var next = binding.Resolve(node);
            if (previous != null && previous.Label == next.Label && previous.Value == next.Value &&
                previous.Items.SequenceEqual(next.Items)) return;
            previous = next;
            update(next);
        });
    }

    private void Edit(AnswerNode node, string value)
    {
        if (!updating && answer != null) answer.Change(node.Id, value);
    }

    private UIElement Render(AnswerNode node)
    {
        var panel = Stack();
        var heading = Text("", node.Kind == "heading" ? 18 : 14, true);
        if (node.Kind == "heading" || node.Container)
            AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level3);
        Watch(node, n => heading.Text = n.Label);
        if (ShowHeading(node))
            panel.Children.Add(heading);

        var content = node.Kind switch
        {
            "slider" or "input" or "date" or "checkbox" or "options" or "select" or "checklist" => Control(node),
            "row" or "grid" or "tabs" or "accordion" or "column" or "card" => Layout(node),
            "bars" or "line" or "pie" => Chart(node),
            "comparison" or "table" => Table(node),
            "timeline" or "diagram" => Steps(node),
            "quiz" => Quiz(node),
            "button" => Review(node),
            "tasks" or "devices" or "approvals" or "workflows" or "media" or "image" => Connected(node),
            _ => Display(node)
        };
        panel.Children.Add(content);
        return node.Kind is "card" or "metric" or "progress" or "quiz" or "line" or "pie" or "bars" ? Card(panel) : panel;
    }

    private bool ShowHeading(AnswerNode node)
    {
        bool redundant = node.Container && (node.Label == Document.Title ||
            Document.Nodes.Any(parent => parent.Id == node.Parent && parent.Kind is "tabs" or "accordion"));
        bool tableColumns = node.Kind == "table" && node.Value.Length == 0 && node.Label.Contains('|');
        return !redundant && !tableColumns && node.Label.Length != 0 &&
            node.Kind is not ("checkbox" or "badge" or "icon" or "divider");
    }
}
