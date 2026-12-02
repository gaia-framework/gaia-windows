using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Speech
{
    public interface ISpeechService
    {
        Task<Gaia.Sdk.Contracts.Models.Speech.SpeechAudioResult> SynthesizeSpeechAsync(string speechProvider, string text, System.Threading.CancellationToken cancellationToken = default);
        Task<string> RecognizeSpeechAsync(System.IO.Stream audio, System.Threading.CancellationToken cancellationToken = default);
    }
}
