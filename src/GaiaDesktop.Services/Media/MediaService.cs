using Gaia.Sdk.Media;
using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Dto.Media;
using GaiaDesktop.Shared.Services.Media;

namespace GaiaDesktop.Services.Media;

public sealed class MediaService : IMediaService
{
    private readonly IMediaClient _client;

    public MediaService(IMediaClient client)
    {
        _client = client;
    }

    public Task<MediaListResponseDto> ListAsync(MediaListQuery query, CancellationToken cancellationToken = default) =>
        _client.ListMediaAsync(query, cancellationToken);

    public Task<MediaDto> GetAsync(string id, CancellationToken cancellationToken = default) =>
        _client.GetMediaAsync(id, cancellationToken);

    public Task<MediaDto> RemoveFromLibraryAsync(string id, CancellationToken cancellationToken = default) =>
        _client.RemoveFromLibraryAsync(id, cancellationToken);

    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        try
        {
            await _client.DeleteMediaAsync(id, cancellationToken);
        }
        catch (GaiaApiException error)
        {
            throw new MediaServiceException(error.Message, error.Code, error.Retryable, error);
        }
    }
}
