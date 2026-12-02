using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Dto.Media;

namespace Gaia.Sdk.Media;

public sealed class MediaClient : GaiaApiClient, IMediaClient
{
    public MediaClient(
        HttpClient httpClient,
        IGaiaEndpointProvider endpointProvider,
        IGaiaTokenProvider tokenProvider,
        IGaiaAuthRefreshHandler refreshHandler)
        : base(httpClient, endpointProvider, tokenProvider, refreshHandler)
    {
    }

    public Task<MediaListResponseDto> ListMediaAsync(MediaListQuery query, CancellationToken cancellationToken = default)
    {
        var parameters = new List<string>
        {
            $"limit={Math.Clamp(query.Limit, 1, 200)}",
            $"sort={Uri.EscapeDataString(query.Sort)}",
        };
        Add(parameters, "cursor", query.Cursor);
        Add(parameters, "type", query.Type);
        Add(parameters, "origin", query.Origin);
        Add(parameters, "query", query.Query);
        return GetJsonAsync<MediaListResponseDto>($"/media?{string.Join('&', parameters)}", cancellationToken);
    }

    public Task<MediaDto> GetMediaAsync(string id, CancellationToken cancellationToken = default) =>
        GetJsonAsync<MediaDto>($"/media/{Uri.EscapeDataString(id)}", cancellationToken);

    public Task<MediaDto> AddToLibraryAsync(string id, CancellationToken cancellationToken = default) =>
        SendJsonAsync<MediaDto>(HttpMethod.Put, $"/media/{Uri.EscapeDataString(id)}/library", null, cancellationToken);

    public Task<MediaDto> RemoveFromLibraryAsync(string id, CancellationToken cancellationToken = default) =>
        SendJsonAsync<MediaDto>(HttpMethod.Delete, $"/media/{Uri.EscapeDataString(id)}/library", null, cancellationToken);

    public Task DeleteMediaAsync(string id, CancellationToken cancellationToken = default) =>
        SendForSuccessAsync(HttpMethod.Delete, $"/media/{Uri.EscapeDataString(id)}", cancellationToken: cancellationToken);

    private static void Add(List<string> parameters, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) parameters.Add($"{name}={Uri.EscapeDataString(value)}");
    }
}
