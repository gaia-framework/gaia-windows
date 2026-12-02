using Gaia.Sdk.Contracts.Dto.Media;

namespace GaiaDesktop.Shared.Services.Media;

public interface IMediaService
{
    Task<MediaListResponseDto> ListAsync(MediaListQuery query, CancellationToken cancellationToken = default);
    Task<MediaDto> GetAsync(string id, CancellationToken cancellationToken = default);
    Task<MediaDto> RemoveFromLibraryAsync(string id, CancellationToken cancellationToken = default);
    Task DeleteAsync(string id, CancellationToken cancellationToken = default);
}
