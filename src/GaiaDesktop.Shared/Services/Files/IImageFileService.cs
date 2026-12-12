using Gaia.Sdk.Contracts.Models.Model;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Files
{
    public interface IImageFileService
    {
        /// <summary>
        /// Lets the user choose images and returns their temporary file paths.
        /// </summary>
        Task<IEnumerable<string>> ChooseImagesAsync();

        Task<IEnumerable<string>> ChooseVideosAsync() => Task.FromResult<IEnumerable<string>>([]);

        Task<IEnumerable<string>> ChooseChatFilesAsync(string kind, ModelInputLimits? limits, IReadOnlyList<string> existingKinds) =>
            kind switch
            {
                "image" => ChooseImagesAsync(),
                "video" => ChooseVideosAsync(),
                _ => Task.FromResult<IEnumerable<string>>([]),
            };

        Task<ChatFileDetails> GetChatFileDetailsAsync(string path) => Task.FromResult(default(ChatFileDetails));

        Task<Stream> OpenChatVideoAsync(string path, CancellationToken cancellationToken) =>
            throw new NotSupportedException("Video uploads are unavailable.");

        Task<Stream> OpenChatClipAsync(string path, CancellationToken cancellationToken) =>
            ChatMediaAttachment.Kind(path) == "video"
                ? OpenChatVideoAsync(path, cancellationToken)
                : throw new NotSupportedException("Audio uploads are unavailable.");

        Task<string> SaveImageToTemporaryAsync(byte[] imageBytes);

        Task<string> ConvertImageToDataUrl(string localUri);

        async Task<string> ConvertImageToDataUrl(string localUri, int maximumBytes, System.Threading.CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var result = await ConvertImageToDataUrl(localUri);
            cancellationToken.ThrowIfCancellationRequested();

            if (result.Length > ((long)maximumBytes + 2) / 3 * 4 + 32)
                throw new System.InvalidOperationException("The selected image exceeds the size limit.");

            return result;
        }
    }
}
