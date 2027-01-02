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

    public Task<CodeSession[]> ListAsync(CancellationToken cancellationToken = default)
        => ListSessionsAsync(null, cancellationToken);

    /// <summary>Assistant only. Keep the conversation filter across every page and reject unrelated rows.</summary>
    public Task<CodeSession[]> ListConversationAsync(string origin, CancellationToken cancellationToken = default)
    {
        RequireConversation(origin);
        return ListSessionsAsync(origin, cancellationToken);
    }

    private async Task<CodeSession[]> ListSessionsAsync(string? origin, CancellationToken cancellationToken)
    {
        var scope = CurrentScope;
        var tasks = new Dictionary<string, CodeSession>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var start = origin == null ? Sessions : Sessions + "?origin=" + Uri.EscapeDataString(origin);
        string route = start;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = await SendScopedAsync<CodeSessionList>(HttpMethod.Get, route, null, cancellationToken, scope);
            AddSessionPage(tasks, page, origin);

            if (string.IsNullOrEmpty(page.Next)) return [.. tasks.Values];
            if (!seen.Add(page.Next)) throw new JsonException("Repeated Code session cursor.");
            route = start + (origin == null ? "?" : "&") + "cursor=" + Uri.EscapeDataString(page.Next);
        }
    }

    private static void AddSessionPage(Dictionary<string, CodeSession> tasks, CodeSessionList page, string? origin)
    {
        if (page.Sessions == null) throw new JsonException("Invalid Code session list.");
        foreach (var item in page.Sessions)
        {
            if (item == null || item.Version <= 0 || !ValidId(item.Id))
                throw new JsonException("Invalid Code session list.");

            if (origin != null && item.Origin != origin) continue;
            if (!tasks.TryGetValue(item.Id, out var previous) || previous.Version < item.Version)
                tasks[item.Id] = item;
        }
    }

    private void RequireConversation(string origin)
    {
        if (Paired) throw new InvalidOperationException("Chat binding requires Assistant.");
        ArgumentException.ThrowIfNullOrWhiteSpace(origin);
        if (origin.Length > 100 || origin.Any(char.IsControl))
            throw new ArgumentException("Invalid conversation ID.", nameof(origin));
    }

    /// <summary>Start one reviewed task. A transcript draft has the same request identity across Assistant clients.</summary>
    public Task<CodeSession> CreateConversationTaskAsync(Guid requestId, string origin, string targetId, string prompt,
        string? model = null, string? draftId = null, CancellationToken cancellationToken = default)
    {
        RequireConversation(origin);
        var body = CreateTurnBody(requestId, targetId, prompt, new CodeTurnOptions(model), null);
        body["origin"] = origin;
        body["additionalTargetIds"] = Array.Empty<string>();
        if (draftId != null)
        {
            if (draftId.Length != 64 || !draftId.All(char.IsAsciiHexDigitLower))
                throw new ArgumentException("Invalid draft ID.", nameof(draftId));

            body["requestId"] = "draft-" + draftId;
        }

        return ReadSessionAsync(HttpMethod.Post, Sessions, body, null, cancellationToken);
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
        => CreateTurnAsync(requestId, targetId, prompt, new CodeTurnOptions(model, reasoning, allowDebug),
            cancellationToken: cancellationToken);

    public Task<CodeSession> CreateTurnAsync(Guid requestId, string targetId, string prompt,
        CodeTurnOptions options, CodeAgentOptions? agents = null, CancellationToken cancellationToken = default)
    {
        var body = CreateTurnBody(requestId, targetId, prompt, options, agents);
        return ReadSessionAsync(HttpMethod.Post, Sessions, body, null, cancellationToken);
    }

    internal static Dictionary<string, object?> CreateTurnBody(Guid requestId, string targetId, string prompt,
        CodeTurnOptions options, CodeAgentOptions? agents)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        if (options.Model != null) ArgumentException.ThrowIfNullOrWhiteSpace(options.Model);

        var body = new Dictionary<string, object?>
        {
            ["requestId"] = requestId,
            ["targetId"] = targetId,
            ["prompt"] = prompt
        };

        ApplyBranch(body, agents?.BranchName);
        agents?.Checkout?.Apply(body, targetId);
        ApplyDelegation(body, agents?.Delegation, agents?.Workspace);
        ApplyTurnOptions(body, options);
        return body;
    }

    private static void ApplyTurnOptions(Dictionary<string, object?> body, CodeTurnOptions options)
    {
        if (options.Model != null) body["model"] = options.Model;
        options.Reasoning.Apply(body, options.Model);
        CodePermissions.Apply(body, options.AllowDebug, options.Permissions);
        ApplyAttachments(body, options.AttachmentIds);
    }

    internal static void ApplyBranch(Dictionary<string, object?> body, string? branch)
    {
        if (branch == null) return;
        ArgumentException.ThrowIfNullOrWhiteSpace(branch);
        if (branch.Length > 128 || branch.Any(char.IsControl))
            throw new ArgumentException("Expected a task branch name of up to 128 characters.", nameof(branch));

        body["branchName"] = branch;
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
        => SubmitTurnAsync(id, requestId, version, prompt, new CodeTurnOptions(model), attempt, cancellationToken);

    public Task<CodeSession> SubmitTurnAsync(string id, Guid requestId, long version, string prompt,
        CodeTurnOptions options, string? attempt = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);
        if (options.Model != null) ArgumentException.ThrowIfNullOrWhiteSpace(options.Model);
        if (attempt != null) ArgumentException.ThrowIfNullOrWhiteSpace(attempt);
        if (attempt != null && options.AllowDebug)
            throw new ArgumentException("Queueing debugger access is not allowed.", nameof(options));
        if (attempt != null && options.Permissions != null)
            throw new ArgumentException("Queued turns use stored session permissions.", nameof(options));

        var body = new Dictionary<string, object?> { ["requestId"] = requestId, ["version"] = version, ["prompt"] = prompt };
        ApplyTurnOptions(body, options);
        if (attempt != null) body["attempt"] = attempt;
        else if (!string.IsNullOrWhiteSpace(options.GithubHead)) body["githubHead"] = options.GithubHead;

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
        if (action is not ("rerun" or "comment" or "stage" or "unstage") && !session.CanPublish(action, Paired))
            throw new ArgumentException("Unsupported review action.", nameof(action));
        if (action == "merge" && (string.IsNullOrWhiteSpace(body) || body != session.Branch))
            throw new ArgumentException("Confirm the exact task branch to merge.", nameof(body));
        if (action == "ready" && body != null)
            throw new ArgumentException("Marking a pull request ready does not accept a message.", nameof(body));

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
        CodeHunkSelection selection, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(selection);
        var (comparison, scope, path, range) = selection;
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
        if (session is not { State: "review", Review: not null, Version: > 0 } && !session.HasRetryEvidence())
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
