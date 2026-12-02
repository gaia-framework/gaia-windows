using GaiaDesktop.Shared.Models.Files;
using GaiaDesktop.Shared.Services.Files;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Storage;

namespace GaiaDesktop.Services.WinUI.FileManagement
{
    public sealed class FileDownloadService : IFileDownloadService
    {
        private static readonly Dictionary<string, string> MimeExtensions =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["image/png"] = ".png",
                ["image/jpeg"] = ".jpg",
                ["image/webp"] = ".webp",
                ["image/gif"] = ".gif",
                ["audio/mpeg"] = ".mp3",
                ["audio/wav"] = ".wav",
                ["audio/mp4"] = ".m4a",
                ["video/mp4"] = ".mp4",
                ["application/pdf"] = ".pdf",
                ["text/plain"] = ".txt",
            };

        private readonly HttpClient _httpClient;
        private readonly IFolderService<StorageFolder> _folderService;

        public FileDownloadService(HttpClient httpClient, IFolderService<StorageFolder> folderService)
        {
            _httpClient = httpClient;
            _folderService = folderService;
        }

        public async Task DownloadFilesToFolderAsync(IReadOnlyList<FileDownloadRequest> files)
        {
            if (files.Count == 0)
            {
                return;
            }

            var folder = await _folderService.OpenFolderPickerAsync();
            if (folder == null)
            {
                return;
            }

            foreach (var file in files)
            {
                var bytes = await ReadBytesAsync(file.Url);
                var fileName = BuildFileName(file);
                var storageFile = await folder.CreateFileAsync(fileName, CreationCollisionOption.GenerateUniqueName);
                await FileIO.WriteBytesAsync(storageFile, bytes);
            }
        }

        private async Task<byte[]> ReadBytesAsync(string url)
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                return await _httpClient.GetByteArrayAsync(uri);
            }

            var localFile = Path.IsPathFullyQualified(url)
                ? await StorageFile.GetFileFromPathAsync(url)
                : await StorageFile.GetFileFromApplicationUriAsync(new Uri(url));
            var buffer = await FileIO.ReadBufferAsync(localFile);
            return buffer.ToArray();
        }

        private static string BuildFileName(FileDownloadRequest request)
        {
            var candidate = request.FileName;
            if (string.IsNullOrWhiteSpace(candidate)
                && Uri.TryCreate(request.Url, UriKind.Absolute, out var uri))
            {
                candidate = Path.GetFileName(uri.LocalPath);
            }

            candidate = SanitizeFileName(candidate);
            var extension = Path.GetExtension(candidate);
            if (string.IsNullOrWhiteSpace(extension))
            {
                extension = request.MimeType != null && MimeExtensions.TryGetValue(request.MimeType, out var mapped)
                    ? mapped
                    : ".bin";
                candidate = $"{(string.IsNullOrWhiteSpace(candidate) ? "gaia-media" : candidate)}{extension}";
            }

            return candidate;
        }

        private static string SanitizeFileName(string? fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
            {
                return string.Empty;
            }

            var invalid = Path.GetInvalidFileNameChars();
            return new string(fileName.Select(character => invalid.Contains(character) ? '_' : character).ToArray()).Trim();
        }
    }
}
