using System;
using System.Threading.Tasks;
using GaiaDesktop.Shared.Services.Audio;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Speech;
using Gaia.Sdk.Speech;
using Gaia.Sdk.Contracts.Dto;
using GaiaDesktop.Shared.Models.Settings;

namespace GaiaDesktop.Services.Speech
{
    public class SpeechService : ISpeechService
    {
        private readonly ISpeechClient _speechClient;
        private readonly IUserSettingsService _userSettingsService;

        public SpeechService(
            ISpeechClient speechClient,
            IUserSettingsService userSettingsService
            )
        {
            _speechClient = speechClient;
            _userSettingsService = userSettingsService;
        }

        public Task<Gaia.Sdk.Contracts.Models.Speech.SpeechAudioResult> SynthesizeSpeechAsync(
            string speechProvider,
            string text,
            System.Threading.CancellationToken cancellationToken = default)
        {
            return _speechClient.SynthesizeAsync(new SpeechSynthesisRequestDto
            {
                Text = text,
                Platform = speechProvider,
                Model = GetSelectedModel(speechProvider),
                VoiceName = _userSettingsService.Get<string>(UserSettings.VoiceName) ?? string.Empty,
            }, cancellationToken);
        }

        private string? GetSelectedModel(string provider)
        {
            var selected = _userSettingsService.Get<string?>(UserSettings.TtsModelKey(provider), null);
            if (string.IsNullOrWhiteSpace(selected)) return null;
            // Never forward another provider's remembered model after switching providers.
            return selected.StartsWith(provider + "/", StringComparison.OrdinalIgnoreCase) ? selected : null;
        }

        public async Task<string> RecognizeSpeechAsync(System.IO.Stream audio, System.Threading.CancellationToken cancellationToken = default)
        {
            const int maxUploadBytes = 25 * 1024 * 1024;
            if (audio.CanSeek && audio.Length == 0)
            {
                throw new InvalidOperationException("The recording was empty.");
            }
            if (audio.CanSeek && audio.Length > maxUploadBytes)
            {
                throw new InvalidOperationException("The recording exceeds the 25 MB upload limit.");
            }

            using var buffer = new System.IO.MemoryStream();
            await audio.CopyToAsync(buffer, cancellationToken);
            if (buffer.Length == 0)
            {
                throw new InvalidOperationException("The recording was empty.");
            }
            if (buffer.Length > maxUploadBytes)
            {
                throw new InvalidOperationException("The recording exceeds the 25 MB upload limit.");
            }

            return await _speechClient.RecognizeAsync(
                buffer.ToArray(),
                platform: _userSettingsService.Get<string>(UserSettings.SpeechProvider),
                cancellationToken: cancellationToken);
        }
    }
}
