using System.Globalization;
using System.Text.Json;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Insights;

/// <summary>Manage Insights for the signed-in owner on a capable GAIA server.</summary>
public sealed partial class InsightsClient(
    HttpClient httpClient,
    IGaiaEndpointProvider endpointProvider,
    IGaiaTokenProvider tokenProvider,
    IGaiaAuthRefreshHandler refreshHandler)
    : GaiaApiClient(httpClient, endpointProvider, tokenProvider, refreshHandler)
{
    private const string Root = "/me/insights";

    public Task<InsightStatus> GetStatusAsync(CancellationToken token = default) =>
        GetJsonAsync<InsightStatus>($"{Root}/status", token);

    public Task<InsightDiagnostics> DiagnosticsAsync(CancellationToken token = default) =>
        GetJsonAsync<InsightDiagnostics>($"{Root}/diagnostics", token);

    public Task<InsightHistoryPreview> PreviewHistoryAsync(int revision, InsightScope scope, CancellationToken token = default) =>
        SendJsonAsync<InsightHistoryPreview>(HttpMethod.Post, $"{Root}/history/preview",
            new { revision, scope.ProjectId, scope.AssistantId }, token);

    public async Task<int> ImportHistoryAsync(int revision, InsightScope scope, string previewId,
        IReadOnlyList<string> ids, CancellationToken token = default) =>
        (await SendJsonAsync<ImportReceipt>(HttpMethod.Post, $"{Root}/history/import",
            new { revision, scope.ProjectId, scope.AssistantId, previewId, ids }, token)).Imported;

    public Task<InsightPreferences> GetPreferencesAsync(CancellationToken token = default) =>
        GetJsonAsync<InsightPreferences>($"{Root}/preferences", token);

    public Task<InsightPreferences> SavePreferencesAsync(InsightPreferences preferences, CancellationToken token = default)
    {
        if (!preferences.HasFocusUntil && !preferences.PreserveTimeZone)
            return SendJsonAsync<InsightPreferences>(HttpMethod.Patch, $"{Root}/preferences", preferences, token);

        var patch = JsonSerializer.SerializeToNode(preferences, GaiaJson.Options)!.AsObject();
        if (preferences.HasFocusUntil)
            patch["focusUntil"] = Instant(preferences.FocusUntil);
        if (preferences.PreserveTimeZone)
            patch.Remove("timeZone");

        return SendJsonAsync<InsightPreferences>(HttpMethod.Patch, $"{Root}/preferences", patch, token);
    }

    public async Task<IReadOnlyList<InsightSource>> GetSourcesAsync(CancellationToken token = default) =>
        (await GetJsonAsync<SourceList>($"{Root}/sources", token)).Sources;

    public async Task<IReadOnlyList<InsightSource>> GetDestinationsAsync(CancellationToken token = default) =>
        (await GetJsonAsync<SourceList>($"{Root}/sources?destinationsOnly=true", token)).Sources;

    public Task<InsightPage> ListAsync(InsightScope? scope = null, bool history = false, string? after = null,
        int limit = 25, CancellationToken token = default) =>
        GetJsonAsync<InsightPage>(Root + Query(scope, history, after, limit), token);

    public Task<InsightPage> BriefingAsync(InsightScope? scope = null, string? after = null, int limit = 25,
        CancellationToken token = default) =>
        GetJsonAsync<InsightPage>($"{Root}/briefing" + Query(scope, false, after, limit), token);

    public Task<InsightCatchUp> CatchUpAsync(InsightScope? scope = null, CancellationToken token = default) =>
        GetJsonAsync<InsightCatchUp>($"{Root}/catch-up" + Query(scope, false, null, null), token);

    /// <summary>Advance just the reviewed batch for this scope. Does not mark individual items read.</summary>
    public async Task<int> AcknowledgeCatchUpAsync(string checkpoint, InsightScope? scope = null,
        CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(checkpoint);
        var result = await SendJsonAsync<ReviewReceipt>(HttpMethod.Post, $"{Root}/catch-up/acknowledge",
            new { scope?.ProjectId, scope?.AssistantId, checkpoint }, token);

        return result.Reviewed;
    }

    public Task<InsightQuietReport> QuietAsync(InsightScope? scope = null, InsightQuietPreview? preview = null,
        CancellationToken token = default) =>
        SendJsonAsync<InsightQuietReport>(HttpMethod.Post, $"{Root}/quiet",
            new { scope?.ProjectId, scope?.AssistantId, preview }, token);

    public Task<Insight> GetAsync(string id, CancellationToken token = default) =>
        GetJsonAsync<Insight>(ItemPath(id), token);

    public async Task<IReadOnlyList<InsightEvidence>> EvidenceAsync(string id, CancellationToken token = default) =>
        (await GetJsonAsync<EvidenceList>($"{ItemPath(id)}/evidence", token)).Evidence;

    public Task<Insight> FeedbackAsync(string id, int revision, string action, DateTimeOffset? until = null,
        CancellationToken token = default) =>
        SendJsonAsync<Insight>(HttpMethod.Post, $"{ItemPath(id)}/feedback",
            new { revision, action, until = Instant(until) }, token);

    public async Task<int> RefreshAsync(InsightScope? scope = null, CancellationToken token = default) =>
        (await SendJsonAsync<RefreshReceipt>(HttpMethod.Post, $"{Root}/refresh", scope ?? new InsightScope(), token)).Queued;

    public async Task<int> ClearHistoryAsync(CancellationToken token = default) =>
        (await SendJsonAsync<DeletionReceipt>(HttpMethod.Delete, $"{Root}/history", null, token)).Cleared;

    public Task<InsightPreview> PreviewAsync(string id, int revision, string action, CancellationToken token = default) =>
        SendJsonAsync<InsightPreview>(HttpMethod.Post, $"{ItemPath(id)}/actions/preview", new { revision, action }, token);

    /// <summary>Preview a reminder without scheduling it. Only custom timing accepts an explicit instant.</summary>
    public Task<InsightPreview> PreviewReminderAsync(string id, int revision, string reminderTiming,
        DateTimeOffset? remindAt = null, CancellationToken token = default)
    {
        if (reminderTiming is not ("deadline" or "before_15m" or "before_1h" or "morning" or "custom" or "in_1h"))
            throw new ArgumentOutOfRangeException(nameof(reminderTiming));
        if ((reminderTiming == "custom") != remindAt.HasValue)
            throw new ArgumentException("Supply an instant only for a custom reminder.", nameof(remindAt));

        return SendJsonAsync<InsightPreview>(HttpMethod.Post, $"{ItemPath(id)}/actions/preview",
            new { revision, action = "create_reminder", reminderTiming, remindAt = Instant(remindAt) }, token);
    }

    private static string? Instant(DateTimeOffset? time) =>
        time?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    public Task<InsightReceipt> ConfirmAsync(string id, int revision, string previewId, CancellationToken token = default) =>
        SendJsonAsync<InsightReceipt>(HttpMethod.Post, $"{ItemPath(id)}/actions", new { revision, previewId }, token);

    public async Task<string?> RequestAnnouncementAsync(string conversationId, string sessionId, CancellationToken token = default) =>
        (await SendJsonAsync<VoiceReceipt>(HttpMethod.Post, $"{Root}/voice", new { conversationId, sessionId }, token)).Announcement;

    private static string ItemPath(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (id is "." or "..")
            throw new ArgumentException("Expected an insight ID.", nameof(id));

        return $"{Root}/{Uri.EscapeDataString(id)}";
    }

    private static string Query(InsightScope? scope, bool history, string? after, int? limit)
    {
        var query = new List<string>();
        if (limit.HasValue) query.Add("limit=" + limit.Value.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrEmpty(scope?.ProjectId)) query.Add("projectId=" + Uri.EscapeDataString(scope.ProjectId));
        if (!string.IsNullOrEmpty(scope?.AssistantId)) query.Add("assistantId=" + Uri.EscapeDataString(scope.AssistantId));
        if (history) query.Add("history=true");
        if (!string.IsNullOrEmpty(after)) query.Add("after=" + Uri.EscapeDataString(after));

        return query.Count == 0 ? "" : "?" + string.Join('&', query);
    }

    private sealed record SourceList(IReadOnlyList<InsightSource> Sources);

    private sealed record EvidenceList(IReadOnlyList<InsightEvidence> Evidence);

    private sealed record RefreshReceipt(int Queued);

    private sealed record ReviewReceipt(int Reviewed);

    private sealed record ImportReceipt(int Imported);

    private sealed record DeletionReceipt(int Cleared);

    private sealed record VoiceReceipt(string? Announcement);
}
