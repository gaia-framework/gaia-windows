using Gaia.Sdk.Code;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class CodePage
{
    private void RenderRecovery(CodeSession? task)
    {
        static Visibility Show(bool enabled) => enabled ? Visibility.Visible : Visibility.Collapsed;

        TaskMenu.Visibility = Show(model.CanArchive || model.CanAcknowledge);
        var ack = model.Acknowledged ? "Undo acknowledgment" : "Acknowledge failure";
        AcknowledgeMenu.Text = ack;
        Acknowledge.Content = ack;
        Acknowledge.Visibility = AcknowledgeMenu.Visibility = Show(model.CanAcknowledge);
        var archive = model.Archived ? "Restore task" : "Archive task";
        ArchiveMenu.Text = archive;
        ArchiveFailure.Content = archive;
        ArchiveFailure.Visibility = ArchiveMenu.Visibility = Show(model.CanArchive);
        TaskMenu.IsEnabled = ArchiveFailure.IsEnabled = Acknowledge.IsEnabled = model.CanChangeTask;
        ContinueTask.IsEnabled = !model.Busy;
        FailureText.Text = task?.FailureSummary() ?? "";
        FailurePanel.Visibility = Show(FailureText.Text.Length != 0);
        var hint = "";
        if (model.CanAcknowledge)
            hint = model.Acknowledged ? "Alert cleared. The failure stays in history."
                : "Clear this alert and keep the task in Recent. The failure stays in history.";
        if (task?.ContinuationAllowed == false) hint += " Reconnect the host or start a new task with a new checkout.";
        if (task?.Failure?.Outcome == "incomplete" && !model.Access.CanRetryCheck(task))
            hint += " Retry requires a configured check, write access and a verified revision.";
        FailureHint.Text = hint.Trim();
        FailureHint.Visibility = Show(FailureHint.Text.Length > 0);
        ViewChanges.Visibility = Show(task?.Review?.Files?.Length > 0);
        ContinueTask.Visibility = Show(model.CanCompose && task?.CanContinue == true);
        RetryCheck.Visibility = Show(model.Access.CanRetryCheck(task));
        RetryCheck.IsEnabled = model.CanRetryCheck;
        AutomationProperties.SetName(Acknowledge, ack);
        AutomationProperties.SetName(ArchiveFailure, archive);
    }

    private void ViewChangesClick(object sender, RoutedEventArgs args)
    {
        if (model.Detail?.Review?.Files?.Length is not > 0) return;
        Diff.Focus(FocusState.Programmatic);
        Review.StartBringIntoView();
    }

    private async void RetryCheckClick(object sender, RoutedEventArgs args)
    {
        if (lifetime is not { } visit || model.Detail is not { } task || !model.CanRetryCheck) return;
        if (await ShowDecisionAsync("Retry check?", Description(
            "Run only the configured check against this revision. The check may have side effects. No instructions will be sent."), "Retry check")
            && lifetime == visit)
            await model.RetryCheckAsync(task, visit.Token);
    }

    private async void AcknowledgeClick(object sender, RoutedEventArgs args)
    {
        if (lifetime is not { } visit || model.Detail is not { } task || !model.CanAcknowledge) return;
        if (await model.OrganizeAsync(task, false, visit.Token) && lifetime == visit && model.Detail == task)
            Acknowledge.Focus(FocusState.Programmatic);
    }

    private async void ArchiveClick(object sender, RoutedEventArgs args)
    {
        if (lifetime is not { } visit || model.Detail is not { } task || !model.CanArchive) return;
        if (await model.OrganizeAsync(task, true, visit.Token) && lifetime == visit && model.Detail == task)
            TaskMenu.Focus(FocusState.Programmatic);
    }
}
