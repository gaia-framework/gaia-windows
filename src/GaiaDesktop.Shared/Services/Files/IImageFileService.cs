using System.Collections.Generic;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Files
{
    public interface IImageFileService
    {
        /// <summary>
                /// Allows the user to choose images and returns the tempoary file paths of the selected images
                /// </summary>
                /// <returns>Temporary file paths of the selected images</returns>
                Task<IEnumerable<string>> ChooseImagesAsync();

        Task<IEnumerable<string>> ChooseVideosAsync() => Task.FromResult<IEnumerable<string>>(System.Array.Empty<string>());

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
