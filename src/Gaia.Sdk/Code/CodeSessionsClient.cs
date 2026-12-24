using System.Text.Json;
using System.Text.Json.Serialization;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Code;

public sealed record CodeCapabilities(bool Enabled, int Version, bool CanCreate, bool CanReview, CodeTarget[]? Targets,
    string[]? Actions = null, bool Interactive = false, bool CanPair = false,
    bool Projects = false, bool ReviewScopes = false, bool SideChat = false,
    string? Model = null, string[]? Models = null, bool Archive = false,
    bool TurnModels = false, bool WorktreeStatus = false, bool Routines = false, bool Ci = false)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool LinkedChecks { get; init; }

    [JsonIgnore]
    public string[] ModelChoices => (Models ?? []).Where(item => !string.IsNullOrWhiteSpace(item))
        .Distinct(StringComparer.Ordinal).ToArray();

    public string? SelectModel(string? previous)
    {
        var choices = ModelChoices;
        if (choices.Length <= 1) return null;
        return previous != null && choices.Contains(previous, StringComparer.Ordinal) ? previous :
            choices.FirstOrDefault(item => item == Model);
    }

    [JsonIgnore]
    public bool Available => Enabled && Version == 1 && (CanCreate || CanReview);

    [JsonIgnore]
    public bool CanRunRoutines => Available && Routines && CanCreate && Targets?.Length > 0;

    public bool CanInspectCi(CodeSession? session)
        => Available && CanReview && Ci && session?.Github == true && !string.IsNullOrWhiteSpace(session.Pushed);

    public bool CanChooseModel(CodeSession? session)
        => Available && CanCreate && ModelChoices.Length > 1 &&
           (session == null || TurnModels && (session.CanContinue || session.CanQueue));

    public bool CanEdit(CodeSession? session)
        => Available && Interactive && session is { State: "review" } &&
           (session.TargetId == null || Targets?.Any(target => target.Id == session.TargetId && target.Interactive) == true);

    public bool CanStageHunks(CodeSession? session) =>
        ReviewScopes && CanEdit(session) && session?.TargetId != null &&
        Allows(session, "stageHunk") && Allows(session, "unstageHunk");

    public bool CanUseTerminal(CodeSession? session)
        => CanEdit(session) && session?.TargetId is { } id &&
           Targets?.Any(target => target.Id == id && !target.Local) == true;

    public bool Allows(CodeSession? session, string action)
        => action is "snapshot" or "recover"
            ? Available && CanReview && Interactive && session is { Version: > 0 } &&
              session.RecoveryRevision(action) != null && Actions?.Contains(action, StringComparer.Ordinal) == true &&
              Targets?.Any(target => target.Id == session.TargetId && target.Interactive) == true
            : Available && CanReview && session is { State: "review", Version: > 0 } &&
           !string.IsNullOrWhiteSpace(session.Review?.Revision) && Actions?.Contains(action, StringComparer.Ordinal) == true &&
           (action switch
           {
               "commit" => session.ReadyToPublish && session.CommitRevision != session.Review.Revision,
               "push" => session.ReadyToPublish && session.HasPushTarget && session.Pushed != session.CommitSha,
               "draft" => session.ReadyToPublish && session.CanDraft,
               _ => true
           });
}

public sealed record CodeTarget(string Id, string Name, string Branch, string Host, bool Shell = false,
    bool Interactive = false, bool Local = false)
{
    [JsonIgnore]
    public string Caption => $"{Name} · {Host} · {Branch}";
}

public sealed record CodeTurn(string Prompt, string Summary, string? Model = null);

public sealed record CodeRoutineReference(string Id, string Name, string Kind, string Revision);

public sealed record CodeSessionList(CodeSession[] Sessions, string? Next = null);

public sealed record CodeSession(string Id, string Title, string Repository, string Branch, string Host,
    string Model, string State, long Version, DateTimeOffset UpdatedAt, string? Message = null, CodeReview? Review = null,
    string? TargetId = null, string? Destination = null, CodeComment[]? Comments = null, string? CommitSha = null,
    CodeTurn[]? History = null, string? Attempt = null, string? QueuedPrompt = null, string? QueuedModel = null,
    string? CommitRevision = null, string? Pushed = null, bool? Github = null, string? PullRequest = null,
    string? InterruptedBase = null)
{
    /// <summary>Identifies an automated run that must not receive a manual handoff.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeRoutineReference? Routine { get; init; }

    internal static string FormatState(string state) => state switch
    {
        "review" => "Ready for review",
        "running" => "Running",
        "queued" => "Queued",
        "stopped" => "Stopped",
        "stopping" => "Stopping",
        "failed" => "Failed",
        "blocked" => "Blocked",
        _ => "Unknown status"
    };

    [JsonIgnore]
    public string StateLabel => FormatState(State);

    public string? RecoveryRevision(string action)
    {
        if (State != "blocked" || Version <= 0) return null;
        var value = action switch
        {
            "snapshot" when Review == null => InterruptedBase,
            "recover" => Review?.Revision,
            _ => null
        };
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    [JsonIgnore]
    public bool InProgress => State is "queued" or "running" or "stopping";

    [JsonIgnore]
    public bool CanStop => State is "queued" or "running";

    [JsonIgnore]
    public bool CanContinue => State is "review" or "failed" or "stopped";

    [JsonIgnore]
    public bool CanQueue => State == "running" && !string.IsNullOrWhiteSpace(Attempt) && QueuedPrompt == null;

    [JsonIgnore]
    public bool ReadyToPublish => Review is { Truncated: false, Checks.Length: > 0 }
        && Review.Checks.All(item => item?.Status == "passed");

    [JsonIgnore]
    public bool HasPushTarget => !string.IsNullOrWhiteSpace(Destination) && !string.IsNullOrWhiteSpace(CommitSha)
        && CommitRevision == Review?.Revision;

    [JsonIgnore]
    public bool CanDraft => Github == true && HasPushTarget && Pushed == CommitSha && PullRequest == null;

    [JsonIgnore]
    public string PublicationSummary => $"{Repository} · {Host}\nBranch  {Branch}\nReview  {Review?.Revision}\n" +
        $"{Review?.Checks?.Length ?? 0} checks passed\n\n" +
        string.Join("\n", (Review?.Files ?? []).OfType<CodeChange>().Select(item => $"{item.Status}  {item.Path}"));
}

public sealed record CodeReview(string Revision, string? Diff, bool Truncated, CodeCheck[]? Checks,
    CodeChange[]? Files = null, string? Base = null);

public sealed record CodeChange(string Path, string Status, string? Previous = null);

public sealed record CodeComment(string Body, string Revision, string? Path = null, int? Line = null);

public sealed record CodePairing(string Code, DateTimeOffset ExpiresAt);

public sealed record CodeCheck(string Name, string Status, string? Output);

/// <summary>Code pilot v1. Reuse the caller-generated request ID when retrying the same mutation.</summary>
public sealed partial class CodeSessionsClient(HttpClient http, IGaiaEndpointProvider endpoint, IGaiaTokenProvider tokens,
    IGaiaAuthRefreshHandler refresh) : GaiaApiClient(http, endpoint, tokens, refresh)
{
    private const string Sessions = "/code/sessions";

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
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        if (model != null) ArgumentException.ThrowIfNullOrWhiteSpace(model);
        object body = model == null ? new { requestId, targetId, prompt } : new { requestId, targetId, prompt, model };
        return ReadSessionAsync(HttpMethod.Post, Sessions, body, null, cancellationToken);
    }

    public Task<CodeSession> ContinueAsync(string id, Guid requestId, long version, string prompt,
        CancellationToken cancellationToken = default)
        => FollowUpAsync(id, requestId, version, prompt, null, null, cancellationToken);

    public Task<CodeSession> FollowUpAsync(string id, Guid requestId, long version, string prompt,
        string? model, string? attempt, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);
        if (model != null) ArgumentException.ThrowIfNullOrWhiteSpace(model);
        if (attempt != null) ArgumentException.ThrowIfNullOrWhiteSpace(attempt);
        var body = new Dictionary<string, object> { ["requestId"] = requestId, ["version"] = version, ["prompt"] = prompt };
        if (model != null) body["model"] = model;
        if (attempt != null) body["attempt"] = attempt;
        return ReadSessionAsync(HttpMethod.Post, Path(id) + (attempt == null ? "/turns" : "/queue"), body, id, cancellationToken);
    }

    public Task<CodeSession> StopAsync(string id, Guid requestId, long version, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);
        return ReadSessionAsync(HttpMethod.Post, Path(id) + "/stop", new { requestId, version }, id, cancellationToken);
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
            (action is "commit" or "push" or "draft" && !session.ReadyToPublish) ||
            (action == "draft" && !session.CanDraft) ||
            (action == "push" && (!session.HasPushTarget || session.Pushed == session.CommitSha)))
            throw new ArgumentException("Unsupported review action.", nameof(action));
        if (action is "comment" or "commit" or "draft")
            ArgumentException.ThrowIfNullOrWhiteSpace(body);
        if (action is "stage" or "unstage")
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (path != null && (action is not ("comment" or "stage" or "unstage") || session.Review.Files?.Any(file => file?.Path == path) != true))
            throw new ArgumentException("Choose a changed file for this action.", nameof(path));
        if (line != null && (path == null || line <= 0))
            throw new ArgumentOutOfRangeException(nameof(line));

        return ReadSessionAsync(HttpMethod.Post, Path(session.Id) + "/actions",
            new { requestId, session.Version, action, session.Review.Revision, body, path, line }, session.Id, cancellationToken);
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
        var result = await SendScopedAsync<CodeProjects>(HttpMethod.Get, "/code/projects", null, token);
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
        var result = CodeProjects.Validate(await SendScopedAsync<CodeProjects>(HttpMethod.Post, "/code/projects", request, token));
        if (result.Version <= version || (sessionIds == null ? result.LinkedChecks != null :
            result.LinkedChecks?.Select(item => item.SessionId).SequenceEqual(sessionIds) != true))
            throw new JsonException("The saved check pair did not match the request.");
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
