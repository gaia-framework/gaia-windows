using System.Text.Json;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Code;

/// <summary>Code pilot v1. Reuse the caller-generated request ID when retrying the same mutation.</summary>
public sealed partial class CodeSessionsClient(HttpClient http, IGaiaEndpointProvider endpoint, IGaiaTokenProvider tokens,
    IGaiaAuthRefreshHandler refresh) : GaiaApiClient(http, endpoint, tokens, refresh)
{
    private const string Sessions = "/code/sessions";
    private const string ProjectsRoute = "/code/projects";

    public async Task<CodeCapabilities?> DiscoverAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await RefreshCapabilitiesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or GaiaApiException)
        {
            return null;
        }
    }

    /// <summary>Propagates transport failures so an open editor can keep unsaved drafts during a retry.</summary>
    public async Task<CodeCapabilities?> RefreshCapabilitiesAsync(CancellationToken cancellationToken = default)
    {
        var capabilities = await SendScopedAsync<CodeCapabilities>(HttpMethod.Get, "/code/capabilities", null, cancellationToken);
        if (capabilities.Targets?.Any(target => target == null || string.IsNullOrWhiteSpace(target.Id)) == true)
            return null;
        return capabilities.Available ? capabilities : null;
    }

    public async Task<CodeSession[]> ListAsync(CancellationToken cancellationToken = default)
    {
        var scope = CurrentScope;
        var tasks = new Dictionary<string, CodeSession>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string route = Sessions;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = await SendScopedAsync<CodeSessionList>(HttpMethod.Get, route, null, cancellationToken, scope);
            if (page.Sessions == null || page.Sessions.Any(item => item == null || item.Version <= 0 || !ValidId(item.Id)))
                throw new JsonException("Invalid Code session list.");

            foreach (var item in page.Sessions)
                if (!tasks.TryGetValue(item.Id, out var previous) || previous.Version < item.Version)
                    tasks[item.Id] = item;

            if (string.IsNullOrEmpty(page.Next)) return [.. tasks.Values];
            if (!seen.Add(page.Next)) throw new JsonException("Repeated Code session cursor.");
            route = Sessions + "?cursor=" + Uri.EscapeDataString(page.Next);
        }
    }

    public Task<CodeSession> GetAsync(string id, CancellationToken cancellationToken = default)
        => ReadSessionAsync(HttpMethod.Get, Path(id), null, id, cancellationToken);

    public Task<CodeSession> CreateAsync(Guid requestId, string targetId, string prompt, CancellationToken cancellationToken = default)
        => CreateWithModelAsync(requestId, targetId, prompt, null, cancellationToken);

    public Task<CodeSession> CreateWithModelAsync(Guid requestId, string targetId, string prompt, string? model,
        CancellationToken cancellationToken = default)
        => CreateTurnAsync(requestId, targetId, prompt, model, false, cancellationToken);

    public Task<CodeSession> CreateTurnAsync(Guid requestId, string targetId, string prompt, string? model,
        bool allowDebug, CancellationToken cancellationToken = default)
        => CreateTurnAsync(requestId, targetId, prompt, model, default, allowDebug, cancellationToken);

    public Task<CodeSession> CreateTurnAsync(Guid requestId, string targetId, string prompt, string? model,
        CodeReasoning reasoning, bool allowDebug, CancellationToken cancellationToken = default)
        => CreateTurnAsync(requestId, targetId, prompt, model, reasoning, allowDebug, null, cancellationToken);

    public Task<CodeSession> CreateTurnAsync(Guid requestId, string targetId, string prompt, string? model,
        CodeReasoning reasoning, bool allowDebug, CodePermissions? permissions, CancellationToken cancellationToken)
        => CreateTurnAsync(requestId, targetId, prompt, model, reasoning, allowDebug, permissions, [], null, cancellationToken);

    public Task<CodeSession> CreateTurnAsync(Guid requestId, string targetId, string prompt, string? model,
        CodeReasoning reasoning, bool allowDebug, CodePermissions? permissions, IReadOnlyList<Guid> attachmentIds,
        string? delegation, CancellationToken cancellationToken)
        => CreateTurnAsync(requestId, targetId, prompt, model, reasoning, allowDebug, permissions, attachmentIds,
            delegation, null, cancellationToken);

    public Task<CodeSession> CreateTurnAsync(Guid requestId, string targetId, string prompt, string? model,
        CodeReasoning reasoning, bool allowDebug, CodePermissions? permissions, IReadOnlyList<Guid> attachmentIds,
        string? delegation, string? agentWorkspace, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        if (model != null) ArgumentException.ThrowIfNullOrWhiteSpace(model);
        var body = CreateTurnBody(requestId, targetId, prompt, model, reasoning, allowDebug, permissions,
            delegation, agentWorkspace);
        ApplyAttachments(body, attachmentIds);
        return ReadSessionAsync(HttpMethod.Post, Sessions, body, null, cancellationToken);
    }

    internal static Dictionary<string, object?> CreateTurnBody(Guid requestId, string targetId, string prompt,
        string? model, CodeReasoning reasoning, bool allowDebug, CodePermissions? permissions, string? delegation,
        string? agentWorkspace = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["requestId"] = requestId,
            ["targetId"] = targetId,
            ["prompt"] = prompt
        };

        ApplyDelegation(body, delegation, agentWorkspace);
        if (model != null) body["model"] = model;
        reasoning.Apply(body, model);
        CodePermissions.Apply(body, allowDebug, permissions);
        return body;
    }

    internal static void ApplyDelegation(Dictionary<string, object?> body, string? delegation, string? agentWorkspace)
    {
        if (delegation == null && agentWorkspace == null) return;
        if (delegation is not ("standard" or "team"))
            throw new ArgumentException("Expected a supported delegation mode.", nameof(delegation));

        body["delegation"] = delegation;
        if (agentWorkspace == null) return;

        if (agentWorkspace is not ("shared" or "isolated"))
            throw new ArgumentException("Expected a supported agent workspace.", nameof(agentWorkspace));

        body["agentEdits"] = true;
        body["agentWorkspace"] = agentWorkspace;
    }

    public Task<CodeSession> ContinueAsync(string id, Guid requestId, long version, string prompt,
        CancellationToken cancellationToken = default)
        => FollowUpAsync(id, requestId, version, prompt, null, null, cancellationToken);

    public Task<CodeSession> FollowUpAsync(string id, Guid requestId, long version, string prompt,
        string? model, string? attempt, CancellationToken cancellationToken = default)
        => SubmitTurnAsync(id, requestId, version, prompt, model, attempt, false, cancellationToken);

    public Task<CodeSession> SubmitTurnAsync(string id, Guid requestId, long version, string prompt,
        string? model, string? attempt, bool allowDebug, CancellationToken cancellationToken = default)
        => SubmitTurnAsync(id, requestId, version, prompt, model, attempt, default, allowDebug, cancellationToken);

    public Task<CodeSession> SubmitTurnAsync(string id, Guid requestId, long version, string prompt,
        string? model, string? attempt, CodeReasoning reasoning, bool allowDebug,
        CancellationToken cancellationToken = default)
        => SubmitTurnAsync(id, requestId, version, prompt, model, attempt, reasoning, allowDebug, null, cancellationToken);

    public Task<CodeSession> SubmitTurnAsync(string id, Guid requestId, long version, string prompt,
        string? model, string? attempt, CodeReasoning reasoning, bool allowDebug,
        CodePermissions? permissions, CancellationToken cancellationToken)
        => SubmitTurnAsync(id, requestId, version, prompt, model, attempt, reasoning, allowDebug, permissions, [], cancellationToken);

    public Task<CodeSession> SubmitTurnAsync(string id, Guid requestId, long version, string prompt,
        string? model, string? attempt, CodeReasoning reasoning, bool allowDebug,
        CodePermissions? permissions, IReadOnlyList<Guid> attachmentIds, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);
        if (model != null) ArgumentException.ThrowIfNullOrWhiteSpace(model);
        if (attempt != null) ArgumentException.ThrowIfNullOrWhiteSpace(attempt);
        if (attempt != null && allowDebug)
            throw new ArgumentException("Queueing debugger access is not allowed.", nameof(allowDebug));
        if (attempt != null && permissions != null)
            throw new ArgumentException("Queued turns use stored session permissions.", nameof(permissions));

        var body = new Dictionary<string, object?> { ["requestId"] = requestId, ["version"] = version, ["prompt"] = prompt };
        reasoning.Apply(body, model);
        if (model != null) body["model"] = model;
        if (attempt != null) body["attempt"] = attempt;
        CodePermissions.Apply(body, allowDebug, permissions);
        ApplyAttachments(body, attachmentIds);

        return ReadSessionAsync(HttpMethod.Post, Path(id) + (attempt == null ? "/turns" : "/queue"), body, id, cancellationToken);
    }

    public Task<CodeSession> StopAsync(string id, Guid requestId, long version, CancellationToken cancellationToken = default)
        => StopAttemptAsync(id, requestId, version, null, cancellationToken);

    /// <summary>Target the observed run even if progress events advance the session version.</summary>
    public Task<CodeSession> StopAttemptAsync(string id, Guid requestId, long version, string? attempt,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);
        if (attempt != null)
            ArgumentException.ThrowIfNullOrWhiteSpace(attempt);

        // Earlier servers may omit the attempt. Retain their exact-version contract.
        object body = attempt == null ? new { requestId, version } : new { requestId, version, attempt };
        return ReadSessionAsync(HttpMethod.Post, Path(id) + "/stop", body, id, cancellationToken);
    }

    public Task<CodePairing> IssuePairingAsync(CancellationToken cancellationToken = default)
        => SendScopedAsync<CodePairing>(HttpMethod.Post, "/code/pairings", new { }, cancellationToken);

    public Task<CodeSession> ActAsync(Guid requestId, CodeSession session, string action, string? body = null,
        string? path = null, int? line = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (action is "snapshot" or "recover")
        {
            if (session.RecoveryRevision(action) is not { } revision || body != null || path != null || line != null)
                throw new ArgumentException("Expected the retained checkout of an interrupted session.", nameof(session));
            return ReadSessionAsync(HttpMethod.Post, Path(session.Id) + "/actions",
                new { requestId, session.Version, action, revision }, session.Id, cancellationToken);
        }
        if (session is not { State: "review", Version: > 0 } || string.IsNullOrWhiteSpace(session.Review?.Revision))
            throw new ArgumentException("Expected a reviewable session.", nameof(session));
        if (action is not ("rerun" or "comment" or "commit" or "push" or "draft" or "stage" or "unstage") ||
            (action is "commit" or "push" or "draft" && !session.CanPublish(action, Paired)))
            throw new ArgumentException("Unsupported review action.", nameof(action));
        ValidateReviewInput(session.Review, action, body, path, line);
        return ReadSessionAsync(HttpMethod.Post, Path(session.Id) + "/actions",
            new { requestId, session.Version, action, session.Review.Revision, body, path, line }, session.Id, cancellationToken);
    }

    private static void ValidateReviewInput(CodeReview review, string action, string? body, string? path, int? line)
    {
        if (action is "comment" or "commit" or "draft")
            ArgumentException.ThrowIfNullOrWhiteSpace(body);
        if (action is "stage" or "unstage")
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (path != null && (action is not ("comment" or "stage" or "unstage") || review.Files?.Any(file => file?.Path == path) != true))
            throw new ArgumentException("Choose a changed file for this action.", nameof(path));
        if (line != null && (path == null || line <= 0))
            throw new ArgumentOutOfRangeException(nameof(line));
    }

    /// <summary>Moves one complete hunk in an index comparison. The caller never supplies a patch.</summary>
    public Task<CodeSession> ChangeHunkAsync(Guid requestId, CodeCapabilities access, CodeSession session,
        CodeReview comparison, string scope, string path, string range, CancellationToken token = default)
    {
        if (!Paired || !access.CanStageHunks(session))
            throw new InvalidOperationException("Hunk staging requires a paired interactive session.");
        if (scope is not ("unstaged" or "staged") || requestId == Guid.Empty || string.IsNullOrWhiteSpace(path) ||
            string.IsNullOrWhiteSpace(range) || comparison.Truncated || string.IsNullOrWhiteSpace(comparison.Base) ||
            string.IsNullOrWhiteSpace(comparison.Revision) || comparison.Base.Contains(':') ||
            comparison.Revision.Contains(':') || scope == "unstaged" && comparison.Revision != session.Review!.Revision)
            throw new ArgumentException("Refresh and choose a complete staged or unstaged comparison.");
        var hunk = $"{comparison.Base}:{comparison.Revision}:{range}";
        if (hunk.Length > 200 || CodeDiff.Parse(comparison).Where(file => file.Path == path)
            .SelectMany(file => file.Lines).Count(line => line.HunkRange == range) != 1)
            throw new ArgumentException("Select one available hunk in this file.");
        var action = scope == "staged" ? "unstageHunk" : "stageHunk";
        return ReadSessionAsync(HttpMethod.Post, Path(session.Id) + "/actions",
            new { requestId, session.Version, action, session.Review!.Revision, path, hunk }, session.Id, token);
    }

    private sealed record WorktreeFreshness(bool Current, long Version);

    public async Task<bool> IsWorktreeCurrentAsync(CodeSession session, CancellationToken token = default)
    {
        if (session is not { State: "review", Review: not null, Version: > 0 })
            throw new ArgumentException("Expected a reviewable session.", nameof(session));
        var result = await SendScopedAsync<WorktreeFreshness>(HttpMethod.Get, Path(session.Id) + "/freshness", null, token);
        return result.Current && result.Version == session.Version;
    }

    public async Task<CodeProjects> ProjectsAsync(CancellationToken token = default)
    {
        var result = await SendScopedAsync<CodeProjects>(HttpMethod.Get, ProjectsRoute, null, token);
        return CodeProjects.Validate(result);
    }

    public Task<CodeProjects> LinkChecksAsync(long version, string first, string second,
        CancellationToken token = default)
    {
        if (first == second || !ValidId(first) || !ValidId(second))
            throw new ArgumentException("Select two different tasks.");
        return SaveLinkedChecksAsync(version, [first, second], token);
    }

    public Task<CodeProjects> UnlinkChecksAsync(long version, CancellationToken token = default)
        => SaveLinkedChecksAsync(version, null, token);

    private async Task<CodeProjects> SaveLinkedChecksAsync(long version, string[]? sessionIds, CancellationToken token)
    {
        if (!Paired) throw new InvalidOperationException("Linked checks require a paired Code client.");
        ArgumentOutOfRangeException.ThrowIfNegative(version);
        object request = sessionIds == null ? new { action = "unlinkChecks", version } :
            new { action = "linkChecks", sessionIds, version };
        var result = CodeProjects.Validate(await SendScopedAsync<CodeProjects>(HttpMethod.Post, ProjectsRoute, request, token));
        if (result.Version <= version || (sessionIds == null ? result.LinkedChecks != null :
            result.LinkedChecks?.Select(item => item.SessionId).SequenceEqual(sessionIds) != true))
            throw new JsonException("The saved check pair did not match the request.");
        return result;
    }

    public async Task<CodeProjects> SaveCheckBatchAsync(long version, IReadOnlyList<CodeSession> sessions,
        CancellationToken token = default)
    {
        if (!Paired) throw new InvalidOperationException("Check groups require a paired Code client.");
        ArgumentOutOfRangeException.ThrowIfNegative(version);
        ArgumentNullException.ThrowIfNull(sessions);
        var rows = sessions.ToArray();
        if (rows.Length is < 2 or > 8 || rows.Any(row => row is not
                { State: "review", Version: > 0, QueuedPrompt: null, Review: not null } ||
                !ValidId(row.Id) || string.IsNullOrWhiteSpace(row.Review.Revision)) ||
            rows.DistinctBy(row => row.Id).Count() != rows.Length)
            throw new ArgumentException("Select two to eight different current reviews.", nameof(sessions));

        var reviews = rows.Select(row => new { sessionId = row.Id, row.Version, row.Review!.Revision }).ToArray();
        var result = CodeProjects.Validate(await SendScopedAsync<CodeProjects>(HttpMethod.Post, ProjectsRoute,
            new { action = "saveCheckBatch", version, reviews }, token));
        if (result.Version <= version || result.CheckBatch is not { } saved || saved.Length != rows.Length ||
            !saved.Zip(rows).All(pair => pair.First.SessionId == pair.Second.Id &&
                pair.First.Version == pair.Second.Version && pair.First.Revision == pair.Second.Review!.Revision))
            throw new JsonException("The saved check group did not match the approved reviews.");
        return result;
    }

    public async Task<CodeProjects> ForgetCheckBatchAsync(long version, CancellationToken token = default)
    {
        if (!Paired) throw new InvalidOperationException("Check groups require a paired Code client.");
        ArgumentOutOfRangeException.ThrowIfNegative(version);
        var result = CodeProjects.Validate(await SendScopedAsync<CodeProjects>(HttpMethod.Post, ProjectsRoute,
            new { action = "forgetCheckBatch", version }, token));
        if (result.Version <= version || result.CheckBatch != null)
            throw new JsonException("The check group was not cleared.");
        return result;
    }

    internal Task<T> ReadWorkspaceAsync<T>(HttpMethod method, string path, object? body, CancellationToken token)
        => SendScopedAsync<T>(method, path, body, token);

    internal Task RevokeAsync(CancellationToken token)
        => SendScopedAsync(HttpMethod.Post, "/code/logout", new { }, token);

    internal async Task<CodeSession> ReadSessionAsync(HttpMethod method, string path, object? body, string? id, CancellationToken token)
    {
        var detail = await SendScopedAsync<CodeSession>(method, path, body, token);
        if (detail.Version <= 0 || !ValidId(detail.Id) || (id != null && detail.Id != id))
            throw new JsonException("Unexpected Code session response.");

        return detail;
    }

    private static bool ValidId(string? id)
        => !string.IsNullOrWhiteSpace(id) && id is not ("." or "..") && id.IndexOfAny(['/', '\\']) < 0;

    internal static string Path(string id)
    {
        if (!ValidId(id))
            throw new ArgumentException("Expected a single session identifier.", nameof(id));

        return Sessions + "/" + Uri.EscapeDataString(id);
    }
}
