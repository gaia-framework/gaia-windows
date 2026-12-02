using System.Collections.Generic;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Files
{
    public interface IFileService
    {
        Task SaveToFileAsync(string filename, string data);

        Task SaveStreamToFileAsync(
            string filename,
            string extension,
            System.Func<System.IO.Stream, System.Threading.CancellationToken, Task> write,
            System.Threading.CancellationToken cancellationToken = default) => throw new System.NotSupportedException("Streaming file export is unavailable.");
    }
}
