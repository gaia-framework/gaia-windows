using System.Text.Json;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Activity;

public sealed partial class ActivityClient
{
    private const string Continuity = "/me/activity/continuity";

    public Task<ActivityContinuity> GetContinuityAsync(ActivityScope? scope = null, CancellationToken token = default)
    {
        var query = new List<string>();
        if (scope?.ProjectId != null)
            query.Add("projectId=" + ActivityChange.Id(scope.ProjectId));
        if (scope?.AssistantId != null)
            query.Add("assistantId=" + ActivityChange.Id(scope.AssistantId));

        var path = query.Count == 0 ? Continuity : Continuity + "?" + string.Join('&', query);
        return SendContinuityAsync(HttpMethod.Get, path, null, token);
    }

    /// <summary>Send one change against the reviewed revision. Refetch on conflict before deciding again.</summary>
    public Task<ActivityContinuity> UpdateContinuityAsync(int revision, ActivityChange change,
        ActivityScope? scope = null, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentOutOfRangeException.ThrowIfNegative(revision);
        var fields = JsonSerializer.SerializeToNode(change.Fields, GaiaJson.Options)!.AsObject();
        fields["revision"] = revision;
        if (scope?.ProjectId != null)
            fields["projectId"] = ActivityChange.Id(scope.ProjectId);
        if (scope?.AssistantId != null)
            fields["assistantId"] = ActivityChange.Id(scope.AssistantId);

        return SendContinuityAsync(HttpMethod.Post, Continuity, fields, token);
    }

    private async Task<ActivityContinuity> SendContinuityAsync(HttpMethod method, string path, object? body, CancellationToken token)
    {
        var state = await SendScopedAsync<ActivityContinuity>(method, path, body, token);
        if (state is not { Revision: >= 0, Total: >= 0, Alerts: not null, Items: not null, Partial: not null,
                Goals: not null, Routines: not null, Suggestions: not null, Lessons: not null } || state.AsOf == default)
            throw new JsonException("The Activity response is incomplete.");

        return state;
    }
}
