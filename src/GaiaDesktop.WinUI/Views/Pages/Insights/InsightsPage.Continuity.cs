using System;
using System.Linq;
using System.Threading.Tasks;
using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.ViewModels.Insights;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class InsightsPage
{
    private void ConnectContinuity()
    {
        ContinuityPane.PlanningRequested += Plan;
        ContinuityPane.ChangeRequested += ChangeLearning;
        ContinuityPane.CheckRequested += CheckStep;
        ContinuityPane.EditRequested += EditGoal;
        ContinuityPane.DelegateRequested += DelegateGoal;
        ContinuityPane.DeleteRequested += DeleteGoal;
        ContinuityPane.ForgetRequested += Forget;
        ContinuityPane.FollowRequested += FollowInsight;
        ContinuityPane.SuggestionRequested += ReviewSuggestion;
        ContinuityPane.LinkRequested += ReviewLink;
        ContinuityPane.BudgetRequested += SaveBudget;
        ContinuityPane.LearningRequested += OpenLearning;
        ContinuityPane.DeliveryRequested += OpenDelivery;
        ContinuityPane.BriefingsRequested += SaveBriefings;
        ContinuityPane.WorkHoursRequested += EditWorkHours;
    }

    private async void Plan(InsightGoalCard? goal)
    {
        if (viewModel.Continuity is not { Planning: not null } panel || dialog != null || !viewModel.CanInteract ||
            token.IsCancellationRequested || XamlRoot == null || goal != null && !panel.Goals.Contains(goal))
            return;

        var editor = new InsightPlanningEditor(panel, goal, viewModel.Now);
        var form = new InsightPlanningForm(editor);
        dialog = new ContentDialog
        {
            Title = goal == null ? "What can I get done?" : "Explore a change",
            RequestedTheme = ActualTheme,
            XamlRoot = XamlRoot,
            PrimaryButtonText = goal == null ? "Find a step" : "Compare",
            DefaultButton = ContentDialogButton.Primary,
            CloseButtonText = "Cancel",
            Content = form
        };
        dialog.PrimaryButtonClick += (_, args) => args.Cancel = !form.Validate(viewModel.Now);
        try
        {
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
                return;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return;
        }
        finally
        {
            dialog = null;
        }

        if (goal == null)
            await viewModel.RecommendAsync(panel, editor.Minutes, editor.Until, form.GoalId, token);
        else if (editor.Scenario != null)
            await viewModel.CompareAsync(panel, goal, editor.Scenario, token);

        ArrangePanels();
        if (!token.IsCancellationRequested && panel == viewModel.Continuity)
            ContinuityPane.FocusPlan();
    }

    private async void OpenLearning() => await OpenSectionAsync("Learning");

    private async void OpenDelivery() => await OpenSectionAsync("Delivery");

    private async void SaveBriefings()
    {
        if (viewModel.Continuity is not { } panel)
            return;

        await viewModel.SaveSpokenBriefingsAsync(panel, token);
        ArrangePanels();
    }

    private void DelegateMeeting(object sender, RoutedEventArgs args)
    {
        if (!viewModel.CanInteract || viewModel.Selected is not { CanDelegateMeeting: true } selected)
            return;

        var meeting = selected.Data;
        var at = meeting.ExpiresAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture);
        var check = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"appointment {meeting.Id} {meeting.Revision} {at}");
        ActivityVisit.Open(new(null, null, Objective: $"Prepare for my meeting on {meeting.ExpiresAt.LocalDateTime:g}",
            Steps: new[] { check, "Review my meeting notes" }));
    }

    private void DelegateGoal(InsightGoalCard card)
    {
        if (!viewModel.CanInteract || viewModel.Continuity?.Goals.Contains(card) != true)
            return;

        ActivityVisit.Open(new(viewModel.Scope.ProjectId, viewModel.Scope.AssistantId, card.Data.Id,
            card.Data.Title, card.Data.Steps.Where(step => !step.Done).Select(step => step.Label).ToArray()));
    }

    private async Task OpenSectionAsync(string key)
    {
        beforeSettings = viewModel.Tab;
        await LoadAsync(InsightTab.Settings, viewModel.Scope);
        if (!token.IsCancellationRequested && viewModel.Tab == InsightTab.Settings && viewModel.Settings != null)
            FocusSettingsSection(key);
    }

    private async void SaveBudget()
    {
        if (viewModel.Continuity is not { } panel)
            return;

        await viewModel.SaveInvestigationBudgetAsync(panel, token);
        ArrangePanels();
    }

    private async void ReviewLink(InsightSituationConnection link, string decision)
    {
        if (viewModel.Continuity is not { } panel || !link.Allows(decision) ||
            !panel.Situations.Any(card => card.Includes(link)))
            return;

        if (decision == "exclude" && !await ConfirmAsync("Exclude this insight?",
            $"GAIA will stop connecting “{link.Data.Title}” to “{link.Situation.Title}”. You can restore it for consideration from Manage links.",
            "Exclude"))
            return;

        await viewModel.ReviewSituationLinkAsync(panel, link, decision, token);
        ArrangePanels();
    }

    private async void ReviewSuggestion(InsightSuggestionCard suggestion, bool accept)
    {
        if (viewModel.Continuity is not { } panel || !panel.Suggestions.Any(item => ReferenceEquals(item, suggestion)))
            return;

        if (accept && suggestion.ReviewChannels)
        {
            await OpenSectionAsync("Delivery");
            return;
        }

        await viewModel.ReviewSuggestionAsync(panel, suggestion, accept, token);
        ArrangePanels();
    }

    private async void OpenContinuity(object sender, RoutedEventArgs args) =>
        await LoadAsync(InsightTab.Continuity, viewModel.Scope);

    private async void FollowInsight(InsightRelatedItem link)
    {
        if (viewModel.Continuity?.Contains(link.Id) != true)
            return;

        await viewModel.SelectAsync(link.Id, token);
        ArrangePanels();
        if (viewModel.Selected != null)
        {
            Detail.ChangeView(null, 0, null, true);
            CloseItem.Focus(FocusState.Programmatic);
        }
    }

    private async void ChangeLearning(InsightLearningChoice choice)
    {
        if (viewModel.Continuity is not { } panel)
            return;

        await viewModel.ChangeLearningAsync(panel, choice, token);
        ArrangePanels();
    }

    private async void CheckStep(InsightStepRow step)
    {
        if (viewModel.Continuity is not { } panel)
            return;

        await viewModel.CheckStepAsync(panel, step, token);
        ArrangePanels();
    }

    private async void Forget(InsightSignalCard? signal)
    {
        if (viewModel.Continuity is not { } panel)
            return;

        var description = signal == null
            ? $"Forget all saved feedback and activity in {panel.Destination}? Other views keep their entries."
            : $"Forget this entry in {panel.Destination}?\n\n{signal.Reason}";
        if (await ConfirmAsync(signal == null ? "Forget feedback and activity?" : "Forget this entry?",
            description, signal == null ? "Forget all" : "Forget"))
        {
            await viewModel.ForgetSignalsAsync(panel, signal, token);
            ArrangePanels();
        }
    }

    private async void DeleteGoal(InsightGoalCard goal)
    {
        if (viewModel.Continuity is not { } panel)
            return;

        if (await ConfirmAsync("Delete goal?", $"Remove “{goal.Data.Title}” and its milestones from {panel.Destination}?", "Delete"))
        {
            await viewModel.DeleteGoalAsync(panel, goal, token);
            ArrangePanels();
        }
    }

    private async void EditWorkHours()
    {
        if (viewModel.Continuity is not { WorkSchedule: { } schedule } panel ||
            dialog != null || !viewModel.CanInteract || token.IsCancellationRequested || XamlRoot == null)
            return;

        var editor = new InsightWorkHoursEditor(schedule, panel.PlanningZone, panel.EditableZone, () => viewModel.Now);
        var prompt = new ContentDialog
        {
            Title = "Working hours",
            RequestedTheme = ActualTheme,
            XamlRoot = XamlRoot,
            PrimaryButtonText = "Save hours",
            CloseButtonText = "Cancel",
            IsPrimaryButtonEnabled = false,
            Content = new InsightWorkHoursForm(editor)
        };
        dialog = prompt;
        editor.PropertyChanged += (_, _) => prompt.IsPrimaryButtonEnabled = editor.CanSave;
        try
        {
            if (await prompt.ShowAsync() != ContentDialogResult.Primary)
                return;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return;
        }
        finally
        {
            dialog = null;
        }

        if (editor.Build() is { } update)
        {
            await viewModel.SaveWorkHoursAsync(panel, update, token, editor.ZoneEditor?.ChangedZone);
            ArrangePanels();
        }
    }

    private async void EditGoal(InsightGoalCard? goal)
    {
        if (viewModel.Continuity is not { } panel || dialog != null || !viewModel.CanInteract ||
            token.IsCancellationRequested || XamlRoot == null)
            return;

        var editor = new InsightGoalEditor(goal?.Data, panel.PlanningZone);
        dialog = new ContentDialog
        {
            Title = goal == null ? "Add goal" : "Edit goal",
            RequestedTheme = ActualTheme,
            XamlRoot = XamlRoot,
            PrimaryButtonText = "Save goal",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            Content = new InsightGoalForm(editor, panel.Destination)
        };
        InsightGoalUpdate? update = null;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            update = editor.Build();
            args.Cancel = update == null;
        };
        try
        {
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || update == null)
                return;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return;
        }
        finally
        {
            dialog = null;
        }

        await viewModel.SaveGoalAsync(panel, update, token);
        ArrangePanels();
    }
}
