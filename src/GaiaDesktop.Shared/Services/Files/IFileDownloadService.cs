using System.Collections.Generic;
using System.Threading.Tasks;
using GaiaDesktop.Shared.Models.Files;

namespace GaiaDesktop.Shared.Services.Files
{
    public interface IFileDownloadService
    {
        /// <summary>
        /// Downloads all requested files to a folder selected by the user.
        /// </summary>
        Task DownloadFilesToFolderAsync(IReadOnlyList<FileDownloadRequest> files);
    }
}
