using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using Windows.Storage.Streams;
using Windows.Storage;
using GaiaDesktop.Shared.Services.Files;
using Windows.Storage.Pickers;
using GaiaDesktop.Shared.Services.Common;
using WinRT.Interop;

namespace GaiaDesktop.Services.WinUI.FileManagement
{
    public class ImageFileService(IWindowHandleService windowHandleService) : IImageFileService
    {
        public Task<IEnumerable<string>> ChooseImagesAsync() => ChooseMediaAsync(false);

        public Task<IEnumerable<string>> ChooseVideosAsync() => ChooseMediaAsync(true);

        private async Task<IEnumerable<string>> ChooseMediaAsync(bool videos)
        {
            var openPicker = new FileOpenPicker
            {
                ViewMode = PickerViewMode.Thumbnail,
                SuggestedStartLocation = videos ? PickerLocationId.VideosLibrary : PickerLocationId.PicturesLibrary,
            };
            foreach (var extension in videos ? new[] { ".mp4" } : new[] { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".avif" })
                openPicker.FileTypeFilter.Add(extension);
            InitializeWithWindow.Initialize(openPicker, windowHandleService.GetWindowHandle());

            var files = await openPicker.PickMultipleFilesAsync();

            if (files.Count > 0)
            {
                if (videos)
                {
                    ulong total = 0;
                    foreach (var file in files)
                    {
                        var size = (await file.GetBasicPropertiesAsync()).Size;
                        if (size == 0) throw new InvalidOperationException("Choose a nonempty MP4 video.");
                        total += size;
                    }
                    if (files.Count > 5 || total > 18 * 1024 * 1024)
                        throw new InvalidOperationException("Video messages allow up to five attachments and 18 MiB.");
                }
                var tempFolder = ApplicationData.Current.TemporaryFolder;
                List<string> imageUris = new List<string>();

                foreach (var file in files)
                {
                    var copiedFile = await file.CopyAsync(tempFolder, file.Name, NameCollisionOption.GenerateUniqueName);
                    string uri = $"ms-appdata:///temp/{Uri.EscapeDataString(copiedFile.Name)}";
                    imageUris.Add(uri);
                }

                return imageUris;
            }
            else
            {
                return Enumerable.Empty<string>();
            }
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

            var file = localUri.StartsWith("ms-appdata:///", StringComparison.OrdinalIgnoreCase) ? await StorageFile.GetFileFromApplicationUriAsync(new Uri(localUri)) : await GetLegacyLocalImageAsync(localUri);
            using (IRandomAccessStream stream = await file.OpenReadAsync())
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (stream.Size > (ulong)maximumBytes)
                    throw new InvalidOperationException("The selected image exceeds the size limit.");

                using var reader = new DataReader(stream.GetInputStreamAt(0));
                var bytes = new byte[stream.Size];
                await reader.LoadAsync((uint)stream.Size);
                cancellationToken.ThrowIfCancellationRequested();
                reader.ReadBytes(bytes);

                return $"data:{ResolveImageMimeType(file)};base64,{Convert.ToBase64String(bytes)}";
            }
        }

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
                _ => throw new InvalidOperationException("The selected file is not a supported image."),
            };
        }
    }
}
