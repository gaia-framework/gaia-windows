using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Models.Integrations;

namespace Gaia.Sdk.Integrations.Desk;

/// <summary>Session-bound review requests. A preparation never submits a decision.</summary>
public sealed class DeskClient(
    HttpClient http,
    IGaiaEndpointProvider endpoint,
    IGaiaTokenProvider tokens,
    IGaiaAuthRefreshHandler refresher) : GaiaApiClient(http, endpoint, tokens, refresher)
{
    public const int MaximumDocumentBytes = 1_000_000;

    private readonly IGaiaAuthorizationNotifications? authority = tokens as IGaiaAuthorizationNotifications;
    private const string Root = "/integrations/desk";

    public Task<DeskOverview> GetOverviewAsync(CancellationToken token = default)
        => SendScopedAsync<DeskOverview>(HttpMethod.Get, Root, null, token);

    public Task<DeskItem> GetItemAsync(string id, CancellationToken token = default)
        => SendScopedAsync<DeskItem>(HttpMethod.Get, ItemPath(id), null, token);

    /// <summary>Check the saved mailbox draft without sending, overwriting or fetching its contents.</summary>
    public Task<DeskDraftCheck> CheckDraftAsync(string id, CancellationToken token = default)
        => SendScopedAsync<DeskDraftCheck>(HttpMethod.Post, ItemPath(id) + "/check-draft", new { }, token);

    /// <summary>Resolve one original message for a user-initiated handoff to the connected provider.</summary>
    public async Task<Uri> GetMessageLinkAsync(
        string provider, string providerAccountId, string messageId, CancellationToken token = default)
    {
        if (provider is not ("google" or "microsoft"))
            throw new ArgumentOutOfRangeException(nameof(provider));

        ArgumentException.ThrowIfNullOrWhiteSpace(providerAccountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);

        var result = await SendScopedAsync<MessageLink>(HttpMethod.Post, Root + "/message-link",
            new { provider, providerAccountId, messageId }, token);

        if (!Uri.TryCreate(result.Url, UriKind.Absolute, out var uri) || !uri.IsWellFormedOriginalString()
            || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0
            || uri.OriginalString.StartsWith("https://@", StringComparison.OrdinalIgnoreCase)
            || !IsMailboxHost(provider, uri.IdnHost))
            throw new InvalidDataException("A link to this message is unavailable.");

        return uri;
    }

    private static bool IsMailboxHost(string provider, string host) => provider == "google"
        ? host == "mail.google.com"
        : host is "outlook.office.com" or "outlook.office365.com" or "outlook.live.com";

    private sealed record MessageLink(string Url);

    public Task<DeskSearch> SearchAsync(
        string source, string provider, string providerAccountId, string query, CancellationToken token = default)
    {
        if (source is not ("contacts" or "mail" or "files" or "destinations"))
            throw new ArgumentOutOfRangeException(nameof(source));

        if (provider is not ("google" or "microsoft"))
            throw new ArgumentOutOfRangeException(nameof(provider));

        ArgumentException.ThrowIfNullOrWhiteSpace(providerAccountId);
        return SendScopedAsync<DeskSearch>(HttpMethod.Post, Root + "/search",
            new { source, provider, providerAccountId, query }, token);
    }

    public Task<DeskItem> PrepareAsync(DeskInput input, CancellationToken token = default)
    {
        if (input.HasUnrecognizedFields())
            throw new ArgumentException("Unsupported Desk input fields.", nameof(input));

        return SendScopedAsync<DeskItem>(HttpMethod.Post, Root + "/prepare", input, token);
    }

    public Task<DeskItem> DecideAsync(
        string id, int revision, string digest, string decision, CancellationToken token = default)
    {
        if (decision is not ("approve" or "cancel"))
            throw new ArgumentOutOfRangeException(nameof(decision));

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(revision);
        ArgumentException.ThrowIfNullOrWhiteSpace(digest);

        return SendScopedAsync<DeskItem>(HttpMethod.Post, ItemPath(id) + "/decision",
            new { decision, revision, digest, reviewVersion = 1 }, token);
    }

    public async Task<DeskDownload> DownloadAsync(string id, CancellationToken token = default)
    {
        var path = ItemPath(id) + "/download";
        var generation = authority?.AuthorizationGeneration;
        var destination = BuildUri(path);

        void EnsureCurrent()
        {
            token.ThrowIfCancellationRequested();

            if (authority?.AuthorizationGeneration != generation || destination != BuildUri(path))
                throw new OperationCanceledException("The GAIA session changed.", token);
        }

        using var response = await SendDownloadAsync(bearer =>
        {
            EnsureCurrent();
            var request = CreateJsonRequest(HttpMethod.Get, path, null, bearer);

            if (request.RequestUri == destination)
                return request;

            request.Dispose();
            throw new OperationCanceledException("The GAIA destination changed.", token);
        }, token);

        if (response.Content.Headers.ContentLength > MaximumDocumentBytes)
            throw new InvalidDataException("The document is too large.");

        await using var input = await response.Content.ReadAsStreamAsync(token);
        using var output = new MemoryStream();
        var buffer = new byte[32 * 1024];

        while (true)
        {
            var count = await input.ReadAsync(buffer, token);

            if (count == 0)
                break;

            if (output.Length + count > MaximumDocumentBytes)
                throw new InvalidDataException("The document is too large.");

            await output.WriteAsync(buffer.AsMemory(0, count), token);
        }

        EnsureCurrent();
        var name = GoogleDownloadLink.SafeFileName(response.Content.Headers.ContentDisposition?.FileNameStar
            ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        return new DeskDownload(name, output.ToArray());
    }

    private static string ItemPath(string id)
        => Guid.TryParseExact(id, "D", out var parsed) && parsed.ToString("D") == id
            ? Root + "/items/" + id
            : throw new ArgumentException("Invalid Desk item.", nameof(id));
}
