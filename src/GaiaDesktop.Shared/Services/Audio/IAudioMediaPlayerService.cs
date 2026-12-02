using System.IO;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Audio
{
    public interface IAudioMediaPlayerService : System.IDisposable
    {
        Task PlayAudioAsync(Stream stream, string? contentType, System.Threading.CancellationToken cancellationToken = default);

        Task PlayAudioAsync(
            Stream stream,
            string? contentType,
            AudioReplayContext context,
            System.Threading.CancellationToken cancellationToken = default) => PlayAudioAsync(stream, contentType, cancellationToken);

        void Stop();
    }
}
