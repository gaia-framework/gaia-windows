using Gaia.Sdk.Contracts.Dto;
using Gaia.Sdk.Contracts.Models.Speech;

namespace Gaia.Sdk.Speech;

public interface ISpeechClient
{
    Task<GetVoicesResponseDto?> GetVoicesAsync(CancellationToken cancellationToken = default);

    Task<bool> CloneVoiceAsync(CloneVoiceParamsDto parameters, CancellationToken cancellationToken = default);

    Task<string> RecognizeAsync(byte[] audio, string fileName = "recording.mp3", string? platform = null, string? model = null, CancellationToken cancellationToken = default);

    Task<SpeechAudioResult> SynthesizeAsync(SpeechSynthesisRequestDto request, CancellationToken cancellationToken = default);
}
