using System;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.WinUI.Controls;
using Gaia.Sdk.Activity;
using GaiaDesktop.Shared.ViewModels.Activity;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class ActivityPage
{
    private async void ReviewAssignmentAdvice(object sender, RoutedEventArgs args)
    {
        if (!vm.CanReviewAdvice || vm.Selected?.Assignment is not { } item)
            return;

        var destination = vm.Resolve(item.ProjectId, item.AssistantId);
        await vm.LoadBriefingAsync(destination, token);
        Render();
        if (disposed || vm.Briefing is not { CanReviewAdvice: true } reviewed ||
            !ReferenceEquals(vm.Selected?.Assignment, item) || !reviewed.Destination.Includes(item))
            return;

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Note(item.Title, true));
        AddAdvice(panel, reviewed, _ => { }, assignment: true);
        await ShowAsync("Past outcomes", panel);
    }

    private async Task<T> ReviewInDialogAsync<T>(Func<Task<T>> review)
    {
        var owner = dialog;
        var enabled = owner?.IsPrimaryButtonEnabled == true;
        if (owner != null)
            owner.IsPrimaryButtonEnabled = false;

        try
        {
            return await review();
        }
        finally
        {
            if (owner != null && owner == dialog)
                owner.IsPrimaryButtonEnabled = enabled;
        }
    }

    private void AddAdvice(StackPanel panel, ActivityBriefing reviewed, Action<ActivityBriefing> changed,
        TextBox? steps = null, ActivityRoutine? routine = null, bool assignment = false)
    {
        if (!reviewed.CanReviewAdvice)
            return;

        var request = new Button { Content = "Review past outcomes" };
        var result = new StackPanel { Spacing = 8 };
        AutomationProperties.SetLiveSetting(result, AutomationLiveSetting.Polite);
        if (!assignment)
            panel.Children.Add(request);
        panel.Children.Add(result);
        var generation = 0;

        void Reset()
        {
            generation++;
            request.Visibility = Visibility.Visible;
            result.Children.Clear();
        }

        if (steps != null)
            steps.TextChanged += (_, _) => Reset();

        void OnDismissed(bool success)
        {
            Reset();
            if (success && vm.Briefing is { } next && CanReuseAdvice(next, reviewed, steps, routine))
            {
                reviewed = next;
                changed(next);
                request.Visibility = Visibility.Collapsed;
                result.Children.Add(Note("Suggestion dismissed."));
                return;
            }

            ReportStaleAdvice(result, reviewed);
        }

        async Task LoadAsync()
        {
            Reset();
            var version = generation;
            request.IsEnabled = false;
            result.Children.Add(Note("Checking comparable outcomes…"));
            var draft = steps?.Text;
            var response = await ReviewInDialogAsync(() => vm.ReviewAdviceAsync(reviewed, draft, routine, token));
            request.IsEnabled = true;
            if (!AdviceVisible(result) || version != generation)
                return;

            result.Children.Clear();
            if (response?.Advice is not { } advice)
            {
                result.Children.Add(Note(NoAdviceMessage(response)));
                return;
            }

            request.Visibility = Visibility.Collapsed;
            var heading = Note(advice.Title, true);
            AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level3);
            result.Children.Add(heading);
            result.Children.Add(Note(advice.Detail));
            AddEvidence(result, reviewed, advice);
            var actions = new WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 6 };

            AddSuggestedCheck(result, actions, reviewed, advice, steps, draft, () => version == generation);

            var dismiss = new Button { Content = "Dismiss suggestion" };
            actions.Children.Add(dismiss);
            result.Children.Add(actions);
            FrameworkElementAutomationPeer.FromElement(result)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            dismiss.Click += async (_, _) => await DismissAdviceAsync(
                dismiss, result, reviewed, advice, () => version == generation, OnDismissed);
        }

        if (assignment)
            result.Loaded += async (_, _) => await LoadAsync();
        else
            request.Click += async (_, _) => await LoadAsync();
    }

    private void ReportStaleAdvice(StackPanel result, ActivityBriefing reviewed)
    {
        result.Children.Add(Note("Activity changed. Close this view and refresh before continuing."));
        if (dialog != null && vm.Briefing != reviewed)
            dialog.IsPrimaryButtonEnabled = false;
    }

    private async Task DismissAdviceAsync(Button dismiss, StackPanel result, ActivityBriefing reviewed,
        ActivityAdvice advice, Func<bool> current, Action<bool> onDismissed)
    {
        if (!current() || !vm.CanAct)
            return;

        dismiss.IsEnabled = false;
        var success = await ReviewInDialogAsync(() => ChangeAsync(reviewed, ActivityChange.DismissAdvice(advice.Id)));
        if (AdviceVisible(result))
            onDismissed(success);
    }

    private bool AdviceVisible(StackPanel result)
    {
        return !disposed && vm.Current && result.IsLoaded;
    }

    private static bool CanReuseAdvice(ActivityBriefing next, ActivityBriefing reviewed, TextBox? steps, ActivityRoutine? routine)
    {
        return (steps == null || ReferenceEquals(next.Editor, reviewed.Editor)) &&
            (routine == null || next.Routines.Any(row => row.Routine.Id == routine.Id && row.Routine.Version == routine.Version));
    }

    private void AddSuggestedCheck(StackPanel result, WrapPanel actions, ActivityBriefing reviewed,
        ActivityAdvice advice, TextBox? steps, string? draft, Func<bool> current)
    {
        if (steps != null && draft != null && vm.SuggestedCheck(reviewed, advice, draft) is { } check)
        {
            var preview = Note(check);
            preview.FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas");
            result.Children.Add(preview);
            var add = new Button { Content = "Add check to draft" };
            AutomationProperties.SetHelpText(add, "Adds the check to the editable steps. No work starts.");
            actions.Children.Add(add);
            add.Click += (_, _) =>
            {
                if (!current() || steps.Text != draft || vm.SuggestedCheck(reviewed, advice, draft) != check)
                    return;

                steps.Text = draft.TrimEnd('\r', '\n') + Environment.NewLine + check;
                steps.SelectionStart = steps.Text.Length;
                steps.Focus(FocusState.Programmatic);
            };
        }
    }

    private string NoAdviceMessage(ActivityAdviceResult? response)
    {
        var adviceMessage = "There isn’t enough comparable evidence to suggest a change.";
        if (response == null)
            adviceMessage = vm.Message.Length > 0 ? vm.Message : "Refresh Activity before reviewing this draft.";

        return adviceMessage;
    }

    private void AddEvidence(StackPanel panel, ActivityBriefing reviewed, ActivityAdvice advice)
    {
        var examples = new StackPanel { Spacing = 6 };
        foreach (var example in advice.Examples)
        {
            var open = new HyperlinkButton
            {
                Content = new TextBlock { Text = example.Title, TextWrapping = TextWrapping.Wrap },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(0, 4, 0, 4)
            };
            AutomationProperties.SetName(open, $"Review evidence for {example.Title}");
            var evidence = new StackPanel { Spacing = 4 };
            examples.Children.Add(open);
            examples.Children.Add(evidence);
            open.Click += async (_, _) =>
            {
                if (!vm.CanAct)
                    return;

                open.IsEnabled = false;
                var row = await ReviewInDialogAsync(() => vm.ReviewExampleAsync(reviewed, advice, example, token));
                if (disposed || !vm.Current || !open.IsLoaded)
                    return;

                open.IsEnabled = row == null;
                evidence.Children.Clear();
                evidence.Children.Add(Note(row?.State ?? "This assignment is unavailable.", true));
                if (row != null)
                    foreach (var step in row.Evidence)
                        evidence.Children.Add(Note($"{step.Title} · {step.Evidence}"));
            };
        }

        panel.Children.Add(new Expander
        {
            Header = "Supporting outcomes", Content = examples,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
        });
    }
}
