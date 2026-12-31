using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using Windows.Storage.Streams;
using Windows.Storage;
using GaiaDesktop.Shared.Services.Files;
using Gaia.Sdk.Contracts.Models.Model;
using Windows.Storage.Pickers;
using GaiaDesktop.Shared.Services.Common;
using WinRT.Interop;

namespace GaiaDesktop.Services.WinUI.FileManagement
{
    public class ImageFileService(IWindowHandleService windowHandleService) : IImageFileService
    {
        private const string ImageKind = "image";
        private const string VideoKind = "video";

        public Task<IEnumerable<string>> ChooseImagesAsync() => ChooseChatFilesAsync(ImageKind, null, Array.Empty<string>());

        public Task<IEnumerable<string>> ChooseVideosAsync() => ChooseChatFilesAsync(VideoKind, null, Array.Empty<string>());

        public async Task<IEnumerable<string>> ChooseChatFilesAsync(
            string kind, ModelInputLimits? limits, IReadOnlyList<string> existingKinds)
        {
            var openPicker = CreatePicker(kind);
            var files = await openPicker.PickMultipleFilesAsync();
            if (files.Count == 0) return Array.Empty<string>();

            await ValidateSelectionAsync(files, kind, limits, existingKinds);
            return await CopySelectionAsync(files, kind);
        }

        private FileOpenPicker CreatePicker(string kind)
        {
            var openPicker = new FileOpenPicker
            {
                ViewMode = PickerViewMode.Thumbnail,
                SuggestedStartLocation = kind switch
                {
                    "audio" => PickerLocationId.MusicLibrary,
                    VideoKind => PickerLocationId.VideosLibrary,
                    _ => PickerLocationId.PicturesLibrary,
                },
            };
            string[] extensions = kind switch
            {
                "audio" => [".wav", ".mp3", ".m4a", ".ogg", ".webm"],
                VideoKind => [".mp4"],
                _ => [".jpg", ".jpeg", ".png", ".webp", ".gif", ".avif"],
            };
            foreach (var extension in extensions)
                openPicker.FileTypeFilter.Add(extension);
            InitializeWithWindow.Initialize(openPicker, windowHandleService.GetWindowHandle());
            return openPicker;
        }

        private static async Task ValidateSelectionAsync(IReadOnlyList<StorageFile> files, string kind,
            ModelInputLimits? limits, IReadOnlyList<string> existingKinds)
        {
            var kinds = existingKinds.Concat(Enumerable.Repeat(kind, files.Count));
            if (ChatMediaAttachment.CountIssue(limits, kinds) is { } issue)
                throw new InvalidOperationException(issue);

            // Reject an invalid batch before copying any files into the app's temporary folder.
            var hasClips = kind != ImageKind || existingKinds.Any(item => item != ImageKind);
            if (ChatMediaAttachment.InlineBudget(limits, hasClips) is int budget)
            {
                var details = new List<ChatFileDetails>();
                foreach (var file in files)
                {
                    details.Add(await GetFileDetailsAsync(file));

                    if (kind == "audio" && file.FileType.Equals(".webm", StringComparison.OrdinalIgnoreCase))
                    {
                        using var stream = await file.OpenStreamForReadAsync();
                        if (!await Task.Run(() => WebmAudioTracks.IsAudioOnly(stream)))
                            throw new InvalidOperationException("Choose an audio-only WebM file.");
                    }
                }

                if (ChatMediaAttachment.FileIssue(limits, budget, details) is { } fileIssue)
                    throw new InvalidOperationException(fileIssue);
            }
        }

        private static async Task<IEnumerable<string>> CopySelectionAsync(IReadOnlyList<StorageFile> files, string kind)
        {
            var tempFolder = ApplicationData.Current.TemporaryFolder;
            List<string> paths = [];

            foreach (var file in files)
            {
                // Keep the original filename in the manifest even when reselecting after a restart.
                var folder = kind == ImageKind ? tempFolder : await tempFolder.CreateFolderAsync(Guid.NewGuid().ToString("N"));
                var copy = await file.CopyAsync(folder, file.Name, NameCollisionOption.GenerateUniqueName);
                var prefix = kind == ImageKind ? "" : folder.Name + "/";
                paths.Add($"ms-appdata:///temp/{prefix}{Uri.EscapeDataString(copy.Name)}");
            }

            return paths;
        }

        public async Task<Stream> OpenChatVideoAsync(string path, CancellationToken cancellationToken)
        {
            if (ChatMediaAttachment.Kind(path) != VideoKind)
                throw new InvalidOperationException("Choose an MP4 video.");

            return await OpenChatClipAsync(path, cancellationToken);
        }

        public async Task<Stream> OpenChatClipAsync(string path, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = await OpenLocalFileAsync(path);
            cancellationToken.ThrowIfCancellationRequested();

            if (ChatMediaAttachment.Kind(file.Name) == ImageKind)
                throw new InvalidOperationException("Choose an audio file or MP4.");

            return await file.OpenStreamForReadAsync();
        }

        public async Task<ChatFileDetails> GetChatFileDetailsAsync(string path) =>
            await GetFileDetailsAsync(await OpenLocalFileAsync(path));

        private static async Task<ChatFileDetails> GetFileDetailsAsync(StorageFile file)
        {
            var size = (long)(await file.GetBasicPropertiesAsync()).Size;
            if (size <= 0) throw new InvalidOperationException("Choose a nonempty file.");

            var mime = ResolveImageMimeType(file);
            var length = 4 * ((size + 2) / 3) + $"data:{mime};base64,".Length;
            var isAudio = ChatMediaAttachment.AudioMime(file.Name) != null;
            var isVideo = mime == "video/mp4";
            TimeSpan? duration = null;
            if (isAudio || isVideo)
            {
                try
                {
                    duration = isAudio
                        ? (await file.Properties.GetMusicPropertiesAsync()).Duration
                        : (await file.Properties.GetVideoPropertiesAsync()).Duration;
                }
                catch (Exception ex) when (ex is NotSupportedException or COMException)
                {
                    // Some containers have no Windows metadata handler. The server validates the recording.
                }
            }

            return new ChatFileDetails(length, isAudio ? duration : null, isVideo ? size : null,
                isAudio ? size : null, isVideo ? duration : null);
        }

        public async Task<string> SaveImageToTemporaryAsync(byte[] imageBytes)
        {
            var fileName = $"{Guid.NewGuid()}.png";
            StorageFolder tempFolder = ApplicationData.Current.TemporaryFolder;
            StorageFile imageFile = await tempFolder.CreateFileAsync(fileName, CreationCollisionOption.ReplaceExisting);
            using (var stream = await imageFile.OpenAsync(FileAccessMode.ReadWrite))
            {
                using (var writer = new DataWriter(stream))
                {
                    writer.WriteBytes(imageBytes);
                    await writer.StoreAsync();
                }
            }

            return $"ms-appdata:///temp/{fileName}";
        }

        public Task<string> ConvertImageToDataUrl(string localUri) => ReadImageAsync(localUri, int.MaxValue, default);

        public Task<string> ConvertImageToDataUrl(string localUri, int maximumBytes, CancellationToken cancellationToken) => ReadImageAsync(localUri, maximumBytes, cancellationToken);

        private static async Task<string> ReadImageAsync(string localUri, int maximumBytes, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var file = await OpenLocalFileAsync(localUri);
            using (IRandomAccessStream stream = await file.OpenReadAsync())
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (stream.Size > (ulong)maximumBytes)
                    throw new InvalidOperationException("The selected attachment exceeds the size limit.");

                using var reader = new DataReader(stream.GetInputStreamAt(0));
                var bytes = new byte[stream.Size];
                await reader.LoadAsync((uint)stream.Size);
                cancellationToken.ThrowIfCancellationRequested();
                reader.ReadBytes(bytes);

                return $"data:{ResolveImageMimeType(file)};base64,{Convert.ToBase64String(bytes)}";
            }
        }

        private static async Task<StorageFile> OpenLocalFileAsync(string localUri) =>
            localUri.StartsWith("ms-appdata:///", StringComparison.OrdinalIgnoreCase) ? await StorageFile.GetFileFromApplicationUriAsync(new Uri(localUri)) : await GetLegacyLocalImageAsync(localUri);

        private static async Task<StorageFile> GetLegacyLocalImageAsync(string localPath)
        {
            var filename = localPath.Replace("Images/", "", StringComparison.OrdinalIgnoreCase).Replace("Images\\", "", StringComparison.OrdinalIgnoreCase);
            var imagesFolder = await ApplicationData.Current.LocalFolder.GetFolderAsync("Images");

            return await imagesFolder.GetFileAsync(filename);
        }

        private static string ResolveImageMimeType(StorageFile file)
        {
            return file.FileType.ToLowerInvariant() switch
            {
                ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                ".webp" => "image/webp",
                ".gif" => "image/gif",
                ".avif" => "image/avif",
                ".mp4" => "video/mp4",
                _ => ChatMediaAttachment.AudioMime(file.Name) ?? throw new InvalidOperationException("Unsupported attachment format."),
            };
        }
    }
}
