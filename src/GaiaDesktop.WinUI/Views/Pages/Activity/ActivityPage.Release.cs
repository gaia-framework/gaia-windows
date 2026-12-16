using System;
using System.Collections.Generic;
using System.Linq;
using Gaia.Sdk.Activity;
using GaiaDesktop.Shared.ViewModels.Activity;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class ActivityPage
{
    private static Expander StepBuilder(TextBox steps, DelegationCapabilities policy, bool writes)
    {
        var body = new StackPanel { Spacing = 10 };
        var picker = new ComboBox
        {
            Header = "Release step",
            PlaceholderText = "Choose a step",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = ReleaseStep.Available(policy, writes).ToList(),
            DisplayMemberPath = nameof(ReleaseStep.Title)
        };
        body.Children.Add(picker);
        body.Children.Add(Note("Add each repository in order. @1 references the verified merge in step 1. Use @3 for the draft created in step 3. Both must match this repository."));
        var fields = new StackPanel { Spacing = 8 };
        var inputs = new Dictionary<ReleaseField, TextBox>();
        var hint = Note("");
        var preview = Note("");
        var add = new Button { Content = "Add step", IsEnabled = false };
        body.Children.Add(fields);
        body.Children.Add(hint);
        body.Children.Add(preview);
        body.Children.Add(add);
        var editor = new Expander
        {
            Header = "Add release step",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = body
        };

        string? Validate()
        {
            if (picker.SelectedItem is not ReleaseStep selected)
                return null;

            var previous = steps.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var values = inputs.ToDictionary(item => item.Key, item => item.Value.Text.Trim());
            hint.Text = string.Join("  ·  ", selected.Inputs.SelectMany(field => field.References(previous, values))
                .Select(value => $"Available {value}"));
            var line = selected.Build(values, previous, out var error);
            if (previous.Length >= policy.MaxSteps)
            {
                error = $"You’ve reached the limit of {policy.MaxSteps} steps.";
                line = null;
            }

            add.IsEnabled = line != null;
            preview.Text = line ?? error;
            return line;
        }

        picker.SelectionChanged += (_, _) =>
        {
            fields.Children.Clear();
            inputs.Clear();
            hint.Text = "";
            preview.Text = "";
            add.IsEnabled = false;
            if (picker.SelectedItem is not ReleaseStep step)
                return;

            foreach (var field in step.Inputs)
            {
                var box = new TextBox
                {
                    Header = field.Label, PlaceholderText = field.Hint, MaxLength = 240,
                    Text = field.Label == "npm distribution tag" ? "latest" : "",
                    IsSpellCheckEnabled = false
                };
                inputs[field] = box;
                fields.Children.Add(box);
                box.TextChanged += (_, _) => Validate();
            }
        };
        steps.TextChanged += (_, _) => Validate();
        add.Click += (_, _) =>
        {
            if (Validate() is not { } line)
                return;

            steps.Text = string.IsNullOrWhiteSpace(steps.Text) ? line : steps.Text.TrimEnd() + Environment.NewLine + line;
            picker.SelectedIndex = -1;
            editor.IsExpanded = false;
            steps.StartBringIntoView();
        };
        return editor;
    }

    private static StackPanel ChangeBudget(ActivityDraft draft, out ComboBox picker)
    {
        var panel = new StackPanel { Spacing = 4 };
        picker = new ComboBox
        {
            Header = "Change limit for this plan",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = Enumerable.Range(0, 17)
                .Select(n => n.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Prepend(draft.Replaces is null ? "Planned changes only" : "Keep previous limit")
                .ToList(),
            SelectedIndex = draft.ChangeLimit + 1 ?? 0
        };
        panel.Children.Add(picker);
        panel.Children.Add(Note("Further changes pause at this limit. Daily limits still apply."));
        return panel;
    }

    private static void AddMetrics(StackPanel panel, DelegationMetrics? metrics)
    {
        if (metrics == null)
            return;

        panel.Children.Add(Note("Account activity", true));
        panel.Children.Add(Note($"{metrics.Completed} completed · {metrics.Failed} failed · {metrics.Uncertain} uncertain"));
        var wait = metrics.PendingNotifications > 0 ? $" · Oldest waiting {metrics.OldestPendingSeconds}s" : "";
        panel.Children.Add(Note($"{metrics.PendingNotifications} notifications waiting{wait}"));
        panel.Children.Add(Note($"{metrics.Retries} retries · {metrics.DuplicateChangesBlocked} duplicate changes prevented"));
        if (metrics.Uncertain > 0)
            panel.Children.Add(Note("Check uncertain outcomes before repeating a change."));
    }
}
