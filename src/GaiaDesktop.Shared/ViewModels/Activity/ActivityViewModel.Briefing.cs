using System.Net;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Activity;
using Gaia.Sdk.Core;

namespace GaiaDesktop.Shared.ViewModels.Activity;

public sealed partial class ActivityViewModel
{
    private readonly Dictionary<ActivityScope, ActivityPlanEditor> editors = [];

    public ActivityDestination DraftDestination(bool showingBriefing) =>
        showingBriefing && Briefing != null ? Briefing.Destination : Filter ?? Destinations[0];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReviewAdvice))]
    public partial ActivityBriefing? Briefing { get; private set; }

    [ObservableProperty]
    public partial bool SupportsBriefing { get; private set; }

    public bool CanOpenBriefing => SupportsBriefing && Online && Selected?.Assignment != null;

    public bool CanReplan => CanOpenBriefing && CanDelegate &&
        Selected?.Assignment is { Status: "paused" or "completed" or "stopped" or "failed" or "expired" } assignment &&
        assignment.Steps.All(step => step.Status is not ("uncertain" or "running") &&
            (step.AuthorizedAt == null || step.Status is "verified" or "confirmed"));

    public bool CanSaveRoutine => CanOpenBriefing &&
        Selected?.Assignment is { Status: "completed", NeedsYou: false, Steps.Count: > 0 } assignment &&
        assignment.Steps.All(step => step.Status is "verified" or "confirmed");

    partial void OnSelectedChanged(ActivityRow? value) => NotifyBriefingActions();

    partial void OnSupportsBriefingChanged(bool value) => NotifyBriefingActions();

    partial void OnOnlineChanged(bool value) => NotifyBriefingActions();

    private void NotifyBriefingActions()
    {
        OnPropertyChanged(nameof(CanOpenBriefing));
        OnPropertyChanged(nameof(CanReplan));
        OnPropertyChanged(nameof(CanReviewAdvice));
        OnPropertyChanged(nameof(CanSaveRoutine));
    }

    public Task LoadBriefingAsync(ActivityDestination destination, CancellationToken token, bool probe = false)
    {
        if (!CanAct)
            return Task.CompletedTask;

        return RunAsync(async () =>
        {
            if (Briefing?.Destination.Scope != destination.Scope)
                Briefing = null;

            try
            {
                await FetchBriefingAsync(destination, token);
            }
            catch (GaiaApiException error) when (error.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                Briefing = null;
                editors.Remove(destination.Scope);
                if (probe)
                    SupportsBriefing = false;
                else
                    Message = "This briefing is unavailable. Choose another destination or refresh Activity.";
            }
            catch (Exception error) when (probe && error is GaiaApiException or HttpRequestException or TaskCanceledException or JsonException)
            {
                // A failed capability probe must not take the regular Activity feed offline.
                Check(token);
            }
        }, token);
    }

    private async Task FetchBriefingAsync(ActivityDestination destination, CancellationToken token)
    {
        Check(token);
        var state = await client.GetContinuityAsync(destination.Scope, token);
        Check(token);
        ShowBriefing(destination, state);
    }

    private void ShowBriefing(ActivityDestination destination, ActivityContinuity state)
    {
        var next = new ActivityBriefing(destination, state, CanDelegate);
        var scope = destination.Scope;
        if (state.Plan == null)
            editors.Remove(scope);
        else if (editors.TryGetValue(scope, out var saved) && saved.Matches(state.Plan))
            next.Editor = saved;
        else
            editors[scope] = next.Editor!;

        Briefing = next;
        SupportsBriefing = true;
    }

    public Task<bool> SaveRoutineAsync(ActivityBriefing reviewed, Assignment assignment, string title, CancellationToken token)
    {
        if (!CanSaveRoutine || !ReferenceEquals(Selected?.Assignment, assignment) || !reviewed.Destination.Includes(assignment))
            return Task.FromResult(false);

        var change = ActivityChange.SaveRoutine(new(assignment.SourceId, assignment.Revision), title);
        return ChangeBriefingAsync(reviewed, change,
            "Check Saved routines first. You can save each successful assignment once. Assignments with feedback or audit warnings are ineligible.", token);
    }

    public Task<bool> ChangeBriefingAsync(ActivityBriefing reviewed, ActivityChange change, CancellationToken token) =>
        ChangeBriefingAsync(reviewed, change, "This briefing or assignment changed. Review the latest version before trying again.", token);

    private async Task<bool> ChangeBriefingAsync(ActivityBriefing reviewed, ActivityChange change, string conflictMessage,
        CancellationToken token)
    {
        if (!CanAct || !ReferenceEquals(Briefing, reviewed))
            return false;

        var success = false;
        await RunAsync(async () =>
        {
            var destination = reviewed.Destination;
            try
            {
                var state = await client.UpdateContinuityAsync(reviewed.State.Revision, change, destination.Scope, token);
                Check(token);
                ShowBriefing(destination, state);
                success = true;
            }
            catch (GaiaApiException error) when (error.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed)
            {
                await FetchBriefingAsync(destination, token);
                Message = conflictMessage;
            }
            catch (GaiaApiException error) when (error.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity)
            {
                Message = "Check the title, timing and steps. A plan can only use steps allowed in this destination.";
            }
        }, token);

        return success && CanAct;
    }

    public async Task<bool> ProposeBriefingPlanAsync(ActivityBriefing reviewed, CancellationToken token)
    {
        if (!CanAct || !ReferenceEquals(reviewed, Briefing) || reviewed.Editor is not { } editor ||
            reviewed.State.Plan is not { } plan || !ActivityDraft.Permissions(Capabilities).Contains(plan.Permission))
            return false;

        Message = editor.Validate(Capabilities!.MaxSteps);
        if (Message.Length > 0)
            return false;

        var proposal = ActivityChange.ProposePlan(plan.Id, editor.Title, ActivityPlanEditor.Lines(editor.Steps));
        if (!await ChangeBriefingAsync(reviewed, proposal, token))
            return false;

        if (Briefing?.State.ProposalId is not { } id)
        {
            Message = "Couldn’t verify the proposal. Refresh Activity before trying again.";
            return false;
        }

        return await OpenLinkedAssignmentAsync(Briefing, id, token, plan);
    }

    public async Task<bool> OpenLinkedAssignmentAsync(ActivityBriefing reviewed, string id, CancellationToken token,
        ActivityPlan? proposed = null)
    {
        if (!CanAct || !ReferenceEquals(Briefing, reviewed) || !Guid.TryParseExact(id, "D", out _))
            return false;

        var success = false;
        await RunAsync(async () =>
        {
            var assignment = await client.GetAsync(id, token);
            Check(token);
            if (!reviewed.Destination.Includes(assignment) ||
                proposed != null && (assignment.Status != "proposed" || assignment.Permission != proposed.Permission ||
                    proposed.ChangeLimit != null && assignment.ChangeLimit != proposed.ChangeLimit))
            {
                Message = "The assignment changed. Refresh Activity to review its current scope and permissions.";
                return;
            }

            SelectAssignment(assignment, id);
            success = true;
        }, token);

        return success && CanAct;
    }
}
