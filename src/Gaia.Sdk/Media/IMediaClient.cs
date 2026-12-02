using Gaia.Sdk.Contracts.Dto.Media;

namespace Gaia.Sdk.Media;

public interface IMediaClient
{
    Task<MediaListResponseDto> ListMediaAsync(MediaListQuery query, CancellationToken cancellationToken = default);
    Task<MediaDto> GetMediaAsync(string id, CancellationToken cancellationToken = default);
    Task<MediaDto> AddToLibraryAsync(string id, CancellationToken cancellationToken = default);
    Task<MediaDto> RemoveFromLibraryAsync(string id, CancellationToken cancellationToken = default);
    Task DeleteMediaAsync(string id, CancellationToken cancellationToken = default);
}
