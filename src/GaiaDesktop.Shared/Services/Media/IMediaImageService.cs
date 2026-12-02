namespace GaiaDesktop.Shared.Services.Media;

public sealed record OriginalImage(byte[] Bytes, string MimeType, string FileName);

public interface IMediaImageService
{
    Task<OriginalImage> ReadAsync(string mediaId, CancellationToken cancellationToken = default);
    Task<OriginalImage> ReadLegacyAsync(Uri uri, CancellationToken cancellationToken = default);
}
