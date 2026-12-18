using Gaia.Sdk.Realtime;
using Gaia.Sdk.Voice;
using Gaia.Sdk.Contracts.Dto.Voice;
using Gaia.Sdk.Contracts.Services.Common;
using Gaia.Sdk.Contracts.Services.Voice;

namespace GaiaDesktop.Services.Voice;

public sealed class RealtimeVoiceSessionService : IRealtimeVoiceSessionService
{
    private readonly IRealtimeClient _realtimeClient;
    private readonly ILoggerService _loggerService;
    private readonly IVoiceClient? _voiceClient;

    public RealtimeVoiceSessionService(IRealtimeClient realtimeClient, ILoggerService loggerService, IVoiceClient? voiceClient = null)
    {
        _realtimeClient = realtimeClient;
        _loggerService = loggerService;
        _voiceClient = voiceClient;
    }

    public async Task<IRealtimeVoiceSession> ConnectVoiceAsync(
        VoiceModelDto model,
        string conversationId,
        string? recoverSessionId = null,
        CancellationToken cancellationToken = default)
    {
        if (model.Runtime == "realtime")
            return await ConnectAsync(model.Provider, conversationId, cancellationToken);

        if (_voiceClient == null || !model.IsLive)
            throw new NotSupportedException("Unsupported voice runtime.");

        return await _voiceClient.ConnectAsync(model, conversationId, recoverSessionId, cancellationToken);
    }

    public async Task<IRealtimeVoiceSession> ConnectAsync(string platform, string? conversationId = null, CancellationToken cancellationToken = default)
    {
        try
        {
            var session = await _realtimeClient.ConnectAsync(new RealtimeConnectOptions { Platform = platform, ConversationId = conversationId, }, cancellationToken);

            return new RealtimeVoiceSession(session);
        }
        catch (Exception ex)
        {
            _loggerService.Error(ex, "Failed to connect realtime voice session.");
            throw;
        }
    }

    private sealed class RealtimeVoiceSession : IRealtimeVoiceSession
    {
        private readonly IRealtimeSession _session;

        public RealtimeVoiceSession(IRealtimeSession session)
        {
            _session = session;
        }

        public bool IsOpen => _session.IsOpen;

        public Task ConfigureAsync(RealtimeVoiceConfigureOptions options, CancellationToken cancellationToken = default)
        {
            return _session.ConfigureAsync(new RealtimeConfigureOptions { UseAudio = options.UseAudio, Instructions = options.Instructions, Tools = options.Tools, Voice = options.Voice, Model = options.Model, }, cancellationToken);
        }

        public Task SendTextAsync(string text, string platform, CancellationToken cancellationToken = default)
        {
            return _session.SendTextAsync(text, platform, cancellationToken);
        }

        public Task SendToolApprovalDecisionAsync(string approvalRequestId, string decision, CancellationToken cancellationToken = default)
        {
            return _session.SendToolApprovalDecisionAsync(approvalRequestId, decision, cancellationToken);
        }

        public Task SendPlaybackCancelledAsync(string continuationId, CancellationToken cancellationToken = default) =>
            _session.SendPlaybackCancelledAsync(continuationId, cancellationToken);

        public Task SendPlaybackCompletedAsync(string continuationId, CancellationToken cancellationToken = default)
        {
            return _session.SendPlaybackCompletedAsync(continuationId, cancellationToken);
        }

        public Task SendAudioAsync(byte[] audio, CancellationToken cancellationToken = default)
        {
            return _session.SendBinaryAsync(audio, cancellationToken);
        }

        public async Task<RealtimeVoiceSessionMessage> ReceiveAsync(CancellationToken cancellationToken = default)
        {
            var message = await _session.ReceiveAsync(cancellationToken);

            return new RealtimeVoiceSessionMessage
            {
                Kind = message.Kind switch
                {
                    RealtimeSessionMessageKind.Text => RealtimeVoiceSessionMessageKind.Text,
                    RealtimeSessionMessageKind.Binary => RealtimeVoiceSessionMessageKind.Binary,
                    _ => RealtimeVoiceSessionMessageKind.Close,
                },
                Text = message.Text,
                Binary = message.Binary,
            };
        }

        public Task CloseAsync(string reason, CancellationToken cancellationToken = default)
        {
            return _session.CloseAsync(reason, cancellationToken);
        }

        public ValueTask DisposeAsync()
        {
            return _session.DisposeAsync();
        }
    }
}
