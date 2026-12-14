using System;
using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.ViewModels.Insights;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class InsightsPage
{
    private void ConnectContinuity()
    {
        ContinuityPane.ChangeRequested += ChangeLearning;
        ContinuityPane.CheckRequested += CheckStep;
        ContinuityPane.EditRequested += EditGoal;
        ContinuityPane.DeleteRequested += DeleteGoal;
        ContinuityPane.ForgetRequested += Forget;
        ContinuityPane.FollowRequested += FollowInsight;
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
            ? $"Forget all remembered feedback in {panel.Destination}? Other views will keep their feedback."
            : $"Forget this feedback in {panel.Destination}?\n\n{signal.Data.Reason}";
        if (await ConfirmAsync("Forget feedback?", description, signal == null ? "Forget all" : "Forget"))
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

    private async void EditGoal(InsightGoalCard? goal)
    {
        if (viewModel.Continuity is not { } panel || dialog != null || !viewModel.CanInteract ||
            token.IsCancellationRequested || XamlRoot == null)
            return;

        var editor = new InsightGoalEditor(goal?.Data);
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
