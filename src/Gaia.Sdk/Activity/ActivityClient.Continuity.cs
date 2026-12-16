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

        return GetJsonAsync<ActivityContinuity>(query.Count == 0 ? Continuity : Continuity + "?" + string.Join('&', query), token);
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

        return SendJsonAsync<ActivityContinuity>(HttpMethod.Post, Continuity, fields, token);
    }
}
