namespace GaiaDesktop.Shared.Models.Files
{
    public sealed record FileDownloadRequest(string Url, string? FileName = null, string? MimeType = null);
}
