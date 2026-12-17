using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Gaia.Sdk.Core;
using Gaia.Sdk.Authentication;

namespace Gaia.Sdk.Realtime;

internal sealed class RealtimeWebSocketSession : IRealtimeSession
{
    private readonly ClientWebSocket _socket;
    private readonly WebSocketRenewalClient? _authorization;
    private readonly byte[] _buffer = new byte[8192];
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    public RealtimeWebSocketSession(
        ClientWebSocket socket,
        WebSocketRenewalFactory? renewal = null,
        string? upgradedToken = null,
        long authorizationGeneration = 0)
    {
        _socket = socket;
        _authorization = renewal?.Create(SendJsonAsync, _socket.Abort, upgradedToken, authorizationGeneration);
    }

    public bool IsOpen => _socket.State == WebSocketState.Open;

    public Task ConfigureAsync(RealtimeConfigureOptions options, CancellationToken cancellationToken = default)
    {
        return SendJsonAsync(new { type = "realtime.configure", payload = new { useAudio = options.UseAudio, instructions = options.Instructions, tools = options.Tools, voice = options.Voice, model = options.Model, }, }, cancellationToken);
    }

    public Task SendTextAsync(string text, string platform, CancellationToken cancellationToken = default)
    {
        return SendJsonAsync(new { text, platform, }, cancellationToken);
    }

    public Task SendToolApprovalDecisionAsync(string approvalRequestId, string decision, CancellationToken cancellationToken = default)
    {
        return SendJsonAsync(new { type = "realtime.tool_approval_decision", approvalRequestId, decision, }, cancellationToken);
    }

    public Task SendPlaybackCancelledAsync(string continuationId, CancellationToken cancellationToken = default) =>
        SendJsonAsync(new { type = "realtime.response.continuation.playback_cancelled", continuationId }, cancellationToken);

    public Task SendPlaybackCompletedAsync(string continuationId, CancellationToken cancellationToken = default)
    {
        return SendJsonAsync(new { type = "realtime.response.continuation.playback_completed", continuationId, }, cancellationToken);
    }

    public async Task SendBinaryAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        if (!IsOpen)
        {
            return;
        }

        await _sendLock.WaitAsync(cancellationToken);

        try
        {
            await _socket.SendAsync(data, WebSocketMessageType.Binary, true, cancellationToken);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public async Task<RealtimeSessionMessage> ReceiveAsync(CancellationToken cancellationToken = default)
    {
        var textBuilder = new StringBuilder();
        using var binaryStream = new MemoryStream();

        while (true)
        {
            var result = await _socket.ReceiveAsync(_buffer, cancellationToken);

            if (result.MessageType == WebSocketMessageType.Close)
            {
                return new RealtimeSessionMessage
                {
                    Kind = RealtimeSessionMessageKind.Close,
                    CloseStatus = result.CloseStatus,
                    CloseStatusDescription = result.CloseStatusDescription,
                };
            }

            if (result.MessageType == WebSocketMessageType.Text)
            {
                textBuilder.Append(Encoding.UTF8.GetString(_buffer, 0, result.Count));

                if (result.EndOfMessage)
                {
                    using var document = JsonDocument.Parse(textBuilder.ToString());

                    if (_authorization?.Consume(document.RootElement) == true)
                    {
                        textBuilder.Clear();
                        continue;
                    }

                    return new RealtimeSessionMessage
                    {
                        Kind = RealtimeSessionMessageKind.Text,
                        Text = textBuilder.ToString(),
                    };
                }

                continue;
            }

            binaryStream.Write(_buffer, 0, result.Count);

            if (result.EndOfMessage)
            {
                return new RealtimeSessionMessage
                {
                    Kind = RealtimeSessionMessageKind.Binary,
                    Binary = binaryStream.ToArray(),
                };
            }
        }
    }

    public async Task CloseAsync(string reason, CancellationToken cancellationToken = default)
    {
        if (_socket.State == WebSocketState.Open || _socket.State == WebSocketState.CloseReceived)
        {
            await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, reason, cancellationToken);

            return;
        }

        if (_socket.State != WebSocketState.Closed && _socket.State != WebSocketState.Aborted)
        {
            _socket.Abort();
        }
    }

    public ValueTask DisposeAsync()
    {
        _authorization?.Dispose();
        _socket.Dispose();

        return ValueTask.CompletedTask;
    }

    private async Task SendJsonAsync(object payload, CancellationToken cancellationToken)
    {
        if (!IsOpen)
        {
            return;
        }

        var json = JsonSerializer.Serialize(payload, GaiaJson.Options);
        var bytes = Encoding.UTF8.GetBytes(json);
        await _sendLock.WaitAsync(cancellationToken);

        try
        {
            await _socket.SendAsync(bytes, WebSocketMessageType.Text, true, cancellationToken);
        }
        finally
        {
            _sendLock.Release();
        }
    }
}
