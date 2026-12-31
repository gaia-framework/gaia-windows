using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed partial class InsightsViewModel
{
    [ObservableProperty]
    public partial bool CanUseContinuity { get; private set; }

    [ObservableProperty]
    public partial InsightContinuityPanel? Continuity { get; private set; }

    private void SetContinuity(InsightContinuity data, InsightContinuityPanel? writtenFrom = null)
    {
        var project = Projects.First(filter => filter.Id == Scope.ProjectId);
        var assistant = Assistants.First(filter => filter.Id == Scope.AssistantId);
        var voiceAvailable = status is { VoiceEnabled: not false, NotificationCeiling: not 0 };
        var panel = new InsightContinuityPanel(data, preferences!, $"{project.Label} · {assistant.Label}", voiceAvailable);

        if (writtenFrom == null)
            panel.RestorePreview(Continuity);
        else
            panel.RecordLocalWrite(writtenFrom);

        Continuity = panel;
        if (Selected != null && !Continuity.Contains(Selected.Data.Id))
            CloseDetail();
    }

    public Task ChangeLearningAsync(InsightContinuityPanel panel, InsightLearningChoice choice, CancellationToken token)
    {
        if (choice.CanChange && panel.Choices.Any(option => ReferenceEquals(choice, option)))
            return ApplyContinuityAsync(panel, () => client.UpdateLearningAsync(panel.Revision, choice.Change, Scope, token),
                choice.Enabled ? "Account option turned off." : "Account option turned on.", token);

        return Task.CompletedTask;
    }

    public Task SaveInvestigationBudgetAsync(InsightContinuityPanel panel, CancellationToken token)
    {
        if (panel.Budget is not { CanSave: true } budget)
            return Task.CompletedTask;

        var update = new InsightLearningUpdate { InvestigationLimit = (int)budget.Limit };
        return ApplyContinuityAsync(panel, () => client.UpdateLearningAsync(panel.Revision, update, Scope, token),
            "Daily investigation limit updated.", token);
    }

    public Task SaveWorkHoursAsync(InsightContinuityPanel panel, InsightWorkday[] schedule, CancellationToken token,
        string? timeZone = null)
    {
        if (panel.WorkSchedule == null || InsightWorkday.ValidationError(schedule) != null)
            return Task.CompletedTask;

        var zone = InsightTimeZoneEditor.Resolve(timeZone)?.Id;
        if (timeZone != null && (panel.EditableZone == null || zone == null))
            return Task.CompletedTask;

        var zoneChanged = zone != null && zone != panel.EditableZone;
        if (!zoneChanged && panel.WorkSchedule.OrderBy(entry => entry.Day).SequenceEqual(schedule.OrderBy(entry => entry.Day)))
            return Task.CompletedTask;

        var update = new InsightLearningUpdate { WorkSchedule = schedule, TimeZone = zoneChanged ? zone : null };
        var confirmation = zoneChanged ? "Working hours and Insights time zone saved." : "Working hours saved for all goals.";
        return ApplyContinuityAsync(panel, () => client.UpdateLearningAsync(panel.Revision, update, Scope, token),
            confirmation, token, reloadPreferences: zoneChanged);
    }

    public Task SaveSpokenBriefingsAsync(InsightContinuityPanel panel, CancellationToken token)
    {
        if (panel.Briefings is not { CanSave: true } options)
            return Task.CompletedTask;

        var update = options.Update;
        return ApplyContinuityAsync(panel, () => client.UpdateLearningAsync(panel.Revision, update, Scope, token),
            "Spoken briefing preference saved.", token);
    }

    public Task ReviewSituationLinkAsync(InsightContinuityPanel panel, InsightSituationConnection link,
        string decision, CancellationToken token)
    {
        if (!link.Allows(decision) || !panel.Situations.Any(situation => situation.Includes(link)))
            return Task.CompletedTask;

        var relation = link.CanChoose && decision == "confirm" ? link.Selection?.Value : null;
        if (link.CanChoose && decision == "confirm" && !link.Relations.Any(item => item.Value == relation))
            return Task.CompletedTask;

        var message = decision switch
        {
            "confirm" => "Insight linked to this goal.",
            "exclude" => "Insight excluded. You can restore it in Manage links.",
            _ => "Insight available for consideration again."
        };
        return ApplyContinuityAsync(panel,
            () => client.ReviewSituationEvidenceAsync(panel.Revision, link.Situation.Id, link.Data.ItemId, decision,
                link.Data.ItemRevision, relation, Scope, token),
            message, token);
    }

    public Task SaveGoalAsync(InsightContinuityPanel panel, InsightGoalUpdate update, CancellationToken token)
    {
        if ((update.Id == null ? panel.CanCreate : panel.Goals.Any(goal => goal.Data.Id == update.Id)))
            return ApplyContinuityAsync(panel, () => client.SaveGoalAsync(panel.Revision, update, Scope, token),
                update.Id == null ? "Goal added." : "Goal updated.", token);

        return Task.CompletedTask;
    }

    public Task CheckStepAsync(InsightContinuityPanel panel, InsightStepRow step, CancellationToken token) =>
        step.CanCheck && panel.Goals.Any(card => card.Steps.Any(row => ReferenceEquals(row, step)))
            ? SaveGoalAsync(panel, step.Toggle(), token)
            : Task.CompletedTask;

    public Task DeleteGoalAsync(InsightContinuityPanel panel, InsightGoalCard goal, CancellationToken token) =>
        panel.Goals.Any(card => ReferenceEquals(goal, card))
            ? ApplyContinuityAsync(panel, () => client.DeleteGoalAsync(panel.Revision, goal.Data.Id, Scope, token),
                "Goal deleted.", token)
            : Task.CompletedTask;

    public Task ForgetSignalsAsync(InsightContinuityPanel panel, InsightSignalCard? signal, CancellationToken token)
    {
        if (panel.HasSignals && (signal == null || panel.Signals.Any(card => ReferenceEquals(signal, card))))
            return ApplyContinuityAsync(panel, () => client.ResetSignalsAsync(panel.Revision, signal?.Data.Id, Scope, token),
                signal == null ? "Feedback forgotten for this view." : "Feedback forgotten.", token);

        return Task.CompletedTask;
    }

    public Task ReviewSuggestionAsync(InsightContinuityPanel panel, InsightSuggestionCard suggestion, bool accept,
        CancellationToken token)
        {
            if ((accept ? suggestion.CanApply : suggestion.CanDismiss) && panel.Suggestions.Any(item => ReferenceEquals(item, suggestion)))
                return ApplyContinuityAsync(panel,
                    () => client.ReviewSuggestionAsync(panel.Revision, suggestion.Data.Id, accept, Scope, token),
                    accept ? suggestion.Confirmation : "Suggestion dismissed.", token);

            return Task.CompletedTask;
        }

    private Task ApplyContinuityAsync(InsightContinuityPanel panel, Func<Task<InsightContinuity>> send,
        string confirmation, CancellationToken token, bool reloadPreferences = false) =>
        RunAsync(async () =>
        {
            if (Tab != InsightTab.Continuity || !CanUseContinuity || !ReferenceEquals(panel, Continuity))
                return;

            var updated = await send();
            Check(token);
            // A changed account option may remove a previously visible investigation.
            if (Selected != null)
                CloseDetail();

            if (reloadPreferences)
                await ReloadAsync(token);
            else
                SetContinuity(updated, panel);

            Message = confirmation;
        }, token);
}
