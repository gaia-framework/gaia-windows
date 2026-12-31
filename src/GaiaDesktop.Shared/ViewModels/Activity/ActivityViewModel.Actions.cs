using System.Net;
using Gaia.Sdk.Activity;
using Gaia.Sdk.Core;

namespace GaiaDesktop.Shared.ViewModels.Activity;

public sealed partial class ActivityViewModel
{
    private const string ReleaseAction = "release";

    private sealed record PendingRequest(string Id, int Revision, string Command, Guid RequestId);

    private PendingRequest? pending;

    public ActivityDraft? Draft { get; private set; }

    public Assignment? Proposal { get; private set; }

    public ActivityHandoff? Handoff { get; private set; }

    public bool CanSetPolicy => Online && Capabilities is
        { Enabled: true, PolicyRevision: >= 0, DailyChangeLimit: >= 0, DailyChangesUsed: >= 0 };

    public Task SetFrozenAsync(DelegationCapabilities reviewed, CancellationToken token)
    {
        if (!CanAct || !CanFreeze || !ReferenceEquals(reviewed, Capabilities) || reviewed.PolicyRevision is not { } revision)
            return Task.CompletedTask;

        return UpdatePolicyAsync(() => client.SetFrozenAsync(!reviewed.Frozen, revision, token), token);
    }

    public Task SetPolicyAsync(DelegationCapabilities reviewed, int? limit, bool? allowContext, CancellationToken token)
    {
        if (!CanAct || !CanSetPolicy || !ReferenceEquals(reviewed, Capabilities) ||
            reviewed.PolicyRevision is not { } revision || limit < 0 || limit > reviewed.DailyChangeLimit ||
            allowContext != null && reviewed.ContextAvailable != true)
            return Task.CompletedTask;

        var policy = new DelegationPolicy(revision, reviewed.Frozen, limit, allowContext);
        return UpdatePolicyAsync(() => client.SetPolicyAsync(policy, token), token);
    }

    private Task UpdatePolicyAsync(Func<Task<DelegationCapabilities>> update, CancellationToken token)
    {
        return RunAsync(async () =>
        {
            try
            {
                var updated = await update();
                Check(token);
                Capabilities = updated;
                await ReadAsync(token, Selected?.Assignment?.SourceId);
            }
            catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.Conflict)
            {
                Capabilities = await client.CapabilitiesAsync(token);
                Check(token);
                await ReadAsync(token, Selected?.Assignment?.SourceId);
                Message = "The account policy changed on another device. Review the latest setting.";
            }
        }, token);
    }

    public bool Allows(Assignment assignment, string command)
    {
        if (command == "authorize")
            return assignment.Status == "proposed" && (IsSingleReminder(assignment) || IsRelease(assignment));

        if (command == "start")
            return assignment.Permission is not ("selected" or ReleaseAction) && ActivityDraft.Permissions(Capabilities).Contains(assignment.Permission) &&
                assignment.Steps.All(s => EvidenceOnly(s) || assignment.Permission == "review" && AllowedChange(assignment, s));

        if (command != "approve")
            return true;

        var next = assignment.Steps.FirstOrDefault(step => step.Status is not ("verified" or "confirmed"));
        return assignment.Status == "review" && next != null && AllowedChange(assignment, next) &&
            (assignment.Permission == "review" || IsSingleReminder(assignment) ||
             assignment.Permission == ReleaseAction && ReleaseOperation.Find(next.Kind) != null);
    }

    private bool IsRelease(Assignment plan)
    {
        if (plan is not { Permission: ReleaseAction, Replaces: null } || Capabilities?.Releases != true)
            return false;

        return plan.Steps.Any(s => ReleaseOperation.Find(s.Kind) != null) && plan.Steps.All(step =>
            step.Status == "pending" && (EvidenceOnly(step) && step.Kind is not ("manual" or "appointment") ||
            ReleaseOperation.Find(step.Kind) != null && AllowedChange(plan, step)));
    }

    private static bool EvidenceOnly(DelegationStep step) =>
        step.Kind is "pr" or ReleaseAction or "npm" or "artifact" or "consumer" or "checks" or "asset" or "lock"
            or "provenance" or "patch" or "ready" or "merged" or "sync" or "published" or "dependency" or "build"
            or "workspace" or "appointment" or "wait" or "manual";

    private bool AllowedChange(Assignment plan, DelegationStep step) =>
        step is { Status: "pending", Detail.Length: > 0, Label.Length: > 0, AuthorizedAt: null, ExecutionId: null } &&
        AllowedEffect(step.Kind) && (step.Kind != "apply-patch" || ReleaseOperation.ReadablePatch(step)) &&
        (step.Kind != "workflow" || step.Version > 0 && plan.AssistantId == null);

    private bool IsSingleReminder(Assignment plan) =>
        Capabilities?.SelectedReminders == true && AllowedEffect("remind") &&
        plan is { Permission: "selected", ProjectId: null, AssistantId: null, Replaces: null } &&
        plan.Steps.Count > 0 && plan.Steps[^1].Kind == "remind" && AllowedChange(plan, plan.Steps[^1]) &&
        plan.Steps.Take(plan.Steps.Count - 1).All(EvidenceOnly);

    private bool AllowedEffect(string kind) =>
        Capabilities is { Enabled: true, Mode: "execute", Frozen: false } policy &&
            kind switch
            {
                "workflow" => policy.Workflows,
                "remind" => policy.Reminders,
                _ => ReleaseOperation.Find(kind)?.Allowed(policy) == true
            };

    public void DiscardDraft()
    {
        Draft = null;
        Proposal = null;
    }

    public Task ProposeAsync(ActivityDraft draft, CancellationToken token)
    {
        if (!CanAct)
            return Task.CompletedTask;

        Proposal = null;
        Draft = draft;
        Message = draft.Validate(Capabilities);
        if (Message.Length != 0)
            return Task.CompletedTask;

        return RunAsync(async () =>
        {
            var proposal = await client.ProposeAsync(draft.Proposal(Now), token);
            Check(token);
            if (proposal.Status != "proposed" || proposal.Permission != draft.Permission ||
                !draft.Destination.Includes(proposal) || proposal.Replaces != draft.Replaces ||
                proposal.GoalId != draft.GoalId || draft.ChangeLimit != null && draft.ChangeLimit != proposal.ChangeLimit)
            {
                Message = "Check the destination, permission and change limit. The returned plan differs from your draft.";
                return;
            }

            Proposal = proposal;
        }, token);
    }

    public Task DecideAsync(Assignment reviewed, string command, CancellationToken token)
    {
        if (!CanAct)
            return Task.CompletedTask;

        var start = command == "start";
        var proposal = ReferenceEquals(reviewed, Proposal);
        if (!IsDecisionCurrent(reviewed, command, proposal, start))
        {
            Message = "This decision has changed. Refresh and review it again.";
            return Task.CompletedTask;
        }

        return RunAsync(async () =>
        {
            var id = start ? reviewed.Id : reviewed.SourceId;
            if (pending == null || pending.Id != id || pending.Revision != reviewed.Revision || pending.Command != command)
                pending = new(id, reviewed.Revision, command, Guid.NewGuid());

            var result = start
                ? await client.StartAsync(id, reviewed.Revision, pending.RequestId, token)
                : await client.CommandAsync(id, command, reviewed.Revision, pending.RequestId, token);
            Check(token);
            pending = null;
            if (proposal)
                DiscardDraft();

            Section = SectionForDecision(result);

            SelectAssignment(result, start ? null : id);
            await ReadAsync(token, result.SourceId);
        }, token, decision: true);
    }

    private bool IsDecisionCurrent(Assignment reviewed, string command, bool proposal, bool start)
    {
        return (proposal || ReferenceEquals(reviewed, Selected?.Assignment)) &&
            reviewed.Actions.Contains(command) && ActivityDecision.For(command) != null &&
            Allows(reviewed, command) && (!start || reviewed.Status == "proposed");
    }

    private static ActivitySection SectionForDecision(Assignment result)
    {
        return result.Status switch
        {
            "completed" when result.NeedsYou => ActivitySection.Now,
            "completed" when result.NextCheckAt != null => ActivitySection.Monitoring,
            "completed" or "stopped" or "failed" or "expired" => ActivitySection.History,
            "monitoring" or "paused" => ActivitySection.Monitoring,
            "waiting" when !result.NeedsYou => ActivitySection.Monitoring,
            _ => ActivitySection.Now
        };
    }

    public Task ShareAsync(Assignment selected, CancellationToken token)
    {
        if (!CanAct || !CanShare || !ReferenceEquals(selected, Selected?.Assignment))
            return Task.CompletedTask;

        return RunAsync(async () =>
        {
            Handoff = null;
            var invitation = await client.ShareAsync(selected.SourceId, token);
            Check(token);
            Handoff = invitation;
        }, token);
    }

    public Task ClaimAsync(string code, CancellationToken token)
    {
        if (!CanAct || !CanClaim || string.IsNullOrWhiteSpace(code))
            return Task.CompletedTask;

        return RunAsync(async () =>
        {
            var result = await client.ClaimAsync(code.Trim(), token);
            Check(token);
            SelectAssignment(result);
        }, token);
    }

    public Task RevokeAsync(CancellationToken token)
    {
        if (Handoff is not { } invitation || !CanInteract)
            return Task.CompletedTask;

        return RunAsync(async () =>
        {
            var revoked = await client.RevokeAsync(invitation.Code, token);
            Check(token);
            Handoff = null;
            if (!revoked)
                Message = "The code has already expired or been used.";
        }, token);
    }

    private async Task RunAsync(Func<Task> action, CancellationToken token, bool decision = false)
    {
        if (!CanInteract)
            return;

        Busy = true;
        Message = "";
        try
        {
            Check(token);
            await action();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || !Current)
        {
            Clear();
        }
        catch (GaiaApiException error) when (decision && error.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed)
        {
            pending = null;
            Proposal = null;
            await ReloadConflictAsync(token);
        }
        catch (Exception error)
        {
            Report(error, decision);
        }
        finally
        {
            if (!Current || token.IsCancellationRequested)
                Clear();

            Busy = false;
        }
    }

    private async Task ReloadConflictAsync(CancellationToken token)
    {
        try
        {
            await ReadAsync(token, Selected?.Assignment?.SourceId);
            Message = "The plan changed. Review the latest version before deciding again.";
        }
        catch (Exception error)
        {
            Report(error, false);
        }
    }

    private void Report(Exception error, bool decision)
    {
        var status = (error as GaiaApiException)?.StatusCode ?? (error as HttpRequestException)?.StatusCode;
        if (status is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
        {
            Clear();
            Message = "Your access changed. Sign in again or check your permissions.";
            return;
        }

        if (status is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            if (Briefing != null)
                editors.Remove(Briefing.Destination.Scope);

            Briefing = null;
            Selected = null;
            Proposal = null;
            ResetList();
            loaded = false;
            destinations.RemoveRange(1, destinations.Count - 1);
        }

        if (status is not (HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity or HttpStatusCode.Conflict))
        {
            Online = false;
            Empty = "";
        }

        Message = status switch
        {
            HttpStatusCode.NotFound or HttpStatusCode.Gone =>
                "This item or code is unavailable. Refresh Activity or check that this server supports it.",
            HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity =>
                "Check the destination, permission, steps and expiration or handoff code.",
            HttpStatusCode.Conflict => "This item or code changed. Refresh and try again.",
            HttpStatusCode.TooManyRequests => "Too many requests. Wait a moment and refresh.",
            _ when decision && pending != null =>
                "Couldn’t verify the outcome. Refresh before deciding again. GAIA won’t repeat this automatically.",
            _ => "Couldn’t refresh Activity. Check the connection and refresh to use controls."
        };
    }
}
