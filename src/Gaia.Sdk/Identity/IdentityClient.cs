using System.Globalization;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Identity;

/// <summary>Manages the signed-in owner's built-in identity or a named Assistant's private identity.</summary>
public sealed class IdentityClient(
    HttpClient httpClient,
    IGaiaEndpointProvider endpointProvider,
    IGaiaTokenProvider tokenProvider,
    IGaiaAuthRefreshHandler refreshHandler)
    : GaiaApiClient(httpClient, endpointProvider, tokenProvider, refreshHandler)
{
    public Task<IdentitySettings> GetSettingsAsync(string? assistantId = null, CancellationToken cancellationToken = default) =>
        GetJsonAsync<IdentitySettings>(Root(assistantId), cancellationToken);

    public Task<IdentitySettings> SetModeAsync(string? assistantId, IdentityMode mode, int revision, CancellationToken cancellationToken = default) =>
        SendJsonAsync<IdentitySettings>(HttpMethod.Put, Root(assistantId), new { mode, revision }, cancellationToken);

    public Task<IdentityJournalPage> GetProfileAsync(string? assistantId = null, string? projectId = null, CancellationToken cancellationToken = default) =>
        GetJsonAsync<IdentityJournalPage>(Root(assistantId) + "/profile" + Query(("projectId", projectId)), cancellationToken);

    public Task<IdentityJournalPage> GetChangesAsync(string? assistantId = null, string? projectId = null, string? cursor = null,
        CancellationToken cancellationToken = default) =>
        GetJsonAsync<IdentityJournalPage>(Root(assistantId) + "/changes" + Query(("projectId", projectId), ("cursor", cursor)), cancellationToken);

    public Task<IdentityJournalEntry> ShareLessonAsync(string assistantId, string entryId, int revision, CancellationToken cancellationToken = default) =>
        SendJsonAsync<IdentityJournalEntry>(HttpMethod.Post, Entry(assistantId, entryId) + "/share", new { revision }, cancellationToken);

    public Task<IdentityJournalPage> ListAsync(string? assistantId = null, string? query = null, string? kind = null,
        string? projectId = null, string? cursor = null, int limit = 25, string? author = null,
        DateTimeOffset? from = null, DateTimeOffset? to = null, string? status = null, CancellationToken cancellationToken = default) =>
        GetJsonAsync<IdentityJournalPage>(Root(assistantId) + "/journal" + Query(("query", query), ("kind", kind),
            ("projectId", projectId), ("cursor", cursor), ("limit", limit.ToString(CultureInfo.InvariantCulture)),
            ("author", author), ("from", Timestamp(from)), ("to", Timestamp(to)), ("status", status)), cancellationToken);

    public Task<IdentityJournalImpact> GetImpactAsync(string? assistantId, string? entryId = null, CancellationToken cancellationToken = default) =>
        GetJsonAsync<IdentityJournalImpact>((entryId is null ? Root(assistantId) + "/journal" : Entry(assistantId, entryId)) + "/impact", cancellationToken);

    public Task<IdentityJournalDetail> GetDetailAsync(string? assistantId, string entryId, CancellationToken cancellationToken = default) =>
        GetJsonAsync<IdentityJournalDetail>(Entry(assistantId, entryId), cancellationToken);

    public Task<IdentityJournalPage> GetRevisionsAsync(string? assistantId, string entryId, CancellationToken cancellationToken = default) =>
        GetJsonAsync<IdentityJournalPage>(Entry(assistantId, entryId) + "/revisions", cancellationToken);

    public Task<IdentityJournalEntry> ChangeEntryAsync(string? assistantId, string entryId, IdentityJournalChange change,
        CancellationToken cancellationToken = default) =>
        SendJsonAsync<IdentityJournalEntry>(HttpMethod.Patch, Entry(assistantId, entryId), change, cancellationToken);

    public Task ForgetAsync(string? assistantId, string entryId, int revision, CancellationToken cancellationToken = default) =>
        SendForSuccessAsync(HttpMethod.Delete, Entry(assistantId, entryId) + Query(("revision", revision.ToString(CultureInfo.InvariantCulture))), null, cancellationToken);

    public Task ResetAsync(string? assistantId, CancellationToken cancellationToken = default) =>
        SendForSuccessAsync(HttpMethod.Delete, Root(assistantId) + "/journal", null, cancellationToken);

    public Task<IdentityReflectionReceipt> ReflectAsync(string? assistantId, string? projectId, CancellationToken cancellationToken = default) =>
        SendJsonAsync<IdentityReflectionReceipt>(HttpMethod.Post, Root(assistantId) + "/reflect",
            new Dictionary<string, string?> { ["projectId"] = projectId }, cancellationToken);

    private static string Root(string? assistantId) =>
        assistantId is null ? "/me/identity" : $"/assistants/{Segment(assistantId)}/identity";

    private static string Entry(string? assistantId, string entryId) => $"{Root(assistantId)}/journal/{Segment(entryId)}";

    private static string? Timestamp(DateTimeOffset? value) =>
        value?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static string Segment(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return Uri.EscapeDataString(id);
    }

    private static string Query(params (string Name, string? Value)[] parameters)
    {
        var values = parameters.Where(p => !string.IsNullOrWhiteSpace(p.Value))
            .Select(p => $"{p.Name}={Uri.EscapeDataString(p.Value!)}");
        var query = string.Join("&", values);
        return query.Length == 0 ? string.Empty : "?" + query;
    }
}
