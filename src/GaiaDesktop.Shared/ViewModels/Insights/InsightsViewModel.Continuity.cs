using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed partial class InsightsViewModel
{
    [ObservableProperty]
    public partial bool CanUseContinuity { get; private set; }

    [ObservableProperty]
    public partial InsightContinuityPanel? Continuity { get; private set; }

    private void SetContinuity(InsightContinuity data)
    {
        var project = Projects.First(filter => filter.Id == Scope.ProjectId);
        var assistant = Assistants.First(filter => filter.Id == Scope.AssistantId);
        Continuity = new(data, preferences!, $"{project.Label} · {assistant.Label}");
        if (Selected != null && !Continuity.Contains(Selected.Data.Id))
            CloseDetail();
    }

    public Task ChangeLearningAsync(InsightContinuityPanel panel, InsightLearningChoice choice, CancellationToken token) =>
        choice.CanChange && panel.Choices.Any(option => ReferenceEquals(choice, option))
            ? ApplyContinuityAsync(panel, () => client.UpdateLearningAsync(panel.Revision, choice.Change, Scope, token),
                choice.Enabled ? "Account option turned off." : "Account option turned on.", token)
            : Task.CompletedTask;

    public Task SaveGoalAsync(InsightContinuityPanel panel, InsightGoalUpdate update, CancellationToken token) =>
        (update.Id == null ? panel.CanCreate : panel.Goals.Any(goal => goal.Data.Id == update.Id))
            ? ApplyContinuityAsync(panel, () => client.SaveGoalAsync(panel.Revision, update, Scope, token),
                update.Id == null ? "Goal added." : "Goal updated.", token)
            : Task.CompletedTask;

    public Task CheckStepAsync(InsightContinuityPanel panel, InsightStepRow step, CancellationToken token) =>
        step.CanCheck && panel.Goals.Any(card => card.Steps.Any(row => ReferenceEquals(row, step)))
            ? SaveGoalAsync(panel, step.Toggle(), token)
            : Task.CompletedTask;

    public Task DeleteGoalAsync(InsightContinuityPanel panel, InsightGoalCard goal, CancellationToken token) =>
        panel.Goals.Any(card => ReferenceEquals(goal, card))
            ? ApplyContinuityAsync(panel, () => client.DeleteGoalAsync(panel.Revision, goal.Data.Id, Scope, token),
                "Goal deleted.", token)
            : Task.CompletedTask;

    public Task ForgetSignalsAsync(InsightContinuityPanel panel, InsightSignalCard? signal, CancellationToken token) =>
        panel.HasSignals && (signal == null || panel.Signals.Any(card => ReferenceEquals(signal, card)))
            ? ApplyContinuityAsync(panel, () => client.ResetSignalsAsync(panel.Revision, signal?.Data.Id, Scope, token),
                signal == null ? "Feedback forgotten for this view." : "Feedback forgotten.", token)
            : Task.CompletedTask;

    private Task ApplyContinuityAsync(InsightContinuityPanel panel, Func<Task<InsightContinuity>> send,
        string confirmation, CancellationToken token) =>
        RunAsync(async () =>
        {
            if (Tab != InsightTab.Continuity || !CanUseContinuity || !ReferenceEquals(panel, Continuity))
                return;

            var updated = await send();
            Check(token);
            // A changed account option may remove a previously visible investigation.
            if (Selected != null)
                CloseDetail();

            SetContinuity(updated);
            Message = confirmation;
        }, token);
}
