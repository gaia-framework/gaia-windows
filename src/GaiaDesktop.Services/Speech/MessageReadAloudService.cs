using GaiaDesktop.Services.Voice;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Services.Audio;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Speech;
using GaiaDesktop.Shared.ViewModels;

namespace GaiaDesktop.Services.Speech
{
    public sealed class MessageReadAloudService : IMessageReadAloudService
    {
        private readonly ISpeechService _speechService;
        private readonly IAudioMediaPlayerService _audioMediaPlayerService;
        private readonly IUserSettingsService _userSettingsService;
        private readonly IInAppNotificationService _inAppNotificationService;
        private readonly ILoggerService _loggerService;
        private CancellationTokenSource? _cancellationSource;
        private ChatMessageViewModel? _activeMessage;
        private int _session;
        private bool _disposed;
        private readonly VoiceMessageReplayService? _voiceReplay;

        public MessageReadAloudService(
            ISpeechService speechService,
            IAudioMediaPlayerService audioMediaPlayerService,
            IUserSettingsService userSettingsService,
            IInAppNotificationService inAppNotificationService,
            ILoggerService loggerService,
            VoiceMessageReplayService? voiceReplay = null)
        {
            _voiceReplay = voiceReplay;
            _speechService = speechService;
            _audioMediaPlayerService = audioMediaPlayerService;
            _userSettingsService = userSettingsService;
            _inAppNotificationService = inAppNotificationService;
            _loggerService = loggerService;
        }

        public async Task ReadAloudAsync(ChatMessageViewModel message)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentNullException.ThrowIfNull(message);

            if (!message.CanReadAloud)
            {
                return;
            }

            var text = ChatContentText.CombineText(message.Content);

            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            var session = Interlocked.Increment(ref _session);
            var cancellationSource = new CancellationTokenSource();
            var previousCancellationSource = Interlocked.Exchange(ref _cancellationSource, cancellationSource);
            previousCancellationSource?.Cancel();

            var previousMessage = _activeMessage;
            _activeMessage = message;

            if (previousMessage != null && !ReferenceEquals(previousMessage, message))
            {
                previousMessage.ReadAloudState = MessageReadAloudState.Idle;
            }

            _audioMediaPlayerService.Stop();
            message.ReadAloudState = MessageReadAloudState.Synthesizing;

            try
            {
                if (message.Voice is { Kind: "spoken" } voice)
                {
                    await ReplayRecordingAsync(message, voice.SessionId, cancellationSource.Token);
                    return;
                }

                var speechProvider = _userSettingsService.Get<string>(UserSettings.SpeechProvider) ?? "openai";
                await using var audio = await _speechService.SynthesizeSpeechAsync(speechProvider, text, cancellationSource.Token);
                cancellationSource.Token.ThrowIfCancellationRequested();

                if (Volatile.Read(ref _session) != session)
                {
                    return;
                }

                message.ReadAloudState = MessageReadAloudState.Playing;
                await _audioMediaPlayerService.PlayAudioAsync(audio.Content, audio.ContentType, cancellationSource.Token);
            }
            catch (OperationCanceledException) when (cancellationSource.IsCancellationRequested)
            {
                // Stopping playback cancels the current read.
            }
            catch (Exception ex)
            {
                if (!cancellationSource.IsCancellationRequested && Volatile.Read(ref _session) == session)
                {
                    _loggerService.Error(ex, "Failed to read an Assistant message aloud.");
                    _inAppNotificationService.Display(message.Voice?.Kind == "spoken" ? "The original recording is unavailable. Open call recordings to refresh or export saved audio." : "Read aloud couldn't play this response. Try again or choose another voice in Settings.", 4000);
                }
            }
            finally
            {
                cancellationSource.Dispose();

                if (Volatile.Read(ref _session) == session)
                {
                    Interlocked.CompareExchange(ref _cancellationSource, null, cancellationSource);
                    _activeMessage = null;
                    message.ReadAloudState = MessageReadAloudState.Idle;
                }
            }
        }

        private Task ReplayRecordingAsync(ChatMessageViewModel message, string sessionId, CancellationToken token)
        {
            if (_voiceReplay == null || string.IsNullOrWhiteSpace(message.RealtimeEntryId))
            {
                _inAppNotificationService.Display("No separate recording is available. Open call recordings.", 5000);
                return Task.CompletedTask;
            }

            return _voiceReplay.PlayAsync(sessionId, message.RealtimeEntryId,
                notice => _inAppNotificationService.Display(notice, 5000),
                () => message.ReadAloudState = MessageReadAloudState.Playing, token);
        }

        public void Stop(ChatMessageViewModel? message = null)
        {
            if (_disposed)
            {
                return;
            }

            var activeMessage = _activeMessage;

            if (message != null && activeMessage != null && !ReferenceEquals(message, activeMessage))
            {
                return;
            }

            Interlocked.Increment(ref _session);

            var cancellationSource = Interlocked.Exchange(ref _cancellationSource, null);
            _activeMessage = null;
            cancellationSource?.Cancel();
            _audioMediaPlayerService.Stop();

            if (activeMessage != null)
            {
                activeMessage.ReadAloudState = MessageReadAloudState.Idle;
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            Stop();
            _disposed = true;
            GC.SuppressFinalize(this);
        }
    }
}
