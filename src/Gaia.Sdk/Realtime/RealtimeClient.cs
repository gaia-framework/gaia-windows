using Gaia.Sdk.Core;
using Gaia.Sdk.Authentication;
using Gaia.Sdk.Contracts.Dto.Realtime;
using System.Net.WebSockets;

namespace Gaia.Sdk.Realtime;

public sealed class RealtimeClient : GaiaApiClient, IRealtimeClient
{
    private readonly IGaiaEndpointProvider _endpointProvider;
    private readonly IGaiaTokenProvider? _tokenProvider;
    private readonly WebSocketRenewalFactory _renewal;

    public RealtimeClient(
        HttpClient httpClient,
        IGaiaEndpointProvider endpointProvider,
        IGaiaTokenProvider tokenProvider,
        IGaiaAuthRefreshHandler refreshHandler) : base(httpClient, endpointProvider, tokenProvider, refreshHandler)
    {
        _endpointProvider = endpointProvider;
        _tokenProvider = tokenProvider;
        _renewal = new(httpClient, endpointProvider, tokenProvider, refreshHandler);
    }

    public Task<RealtimeProvidersResponseDto?> GetProvidersAsync(CancellationToken cancellationToken = default)
    {
        return GetJsonOrDefaultAsync<RealtimeProvidersResponseDto>("/realtime/providers", cancellationToken);
    }

    public async Task<IRealtimeSession> ConnectAsync(RealtimeConnectOptions options, CancellationToken cancellationToken = default)
    {
        var socket = new ClientWebSocket();
        var generation = _renewal.Generation;
        var token = _tokenProvider?.GetAccessToken();

        if (!string.IsNullOrWhiteSpace(token))
        {
            socket.Options.SetRequestHeader("Authorization", $"Bearer {token}");
        }

        try
        {
            await socket.ConnectAsync(BuildRealtimeUri(options.Platform, options.ConversationId), cancellationToken);
        }
        catch
        {
            socket.Dispose();
            throw;
        }

        return new RealtimeWebSocketSession(socket, _renewal, token, generation);
    }

    private Uri BuildRealtimeUri(string platform, string? conversationId)
    {
        var apiUri = new Uri(_endpointProvider.ApiBaseUrl, UriKind.Absolute);
        var websocketScheme = string.Equals(apiUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ? "wss" : "ws";
        var query = $"platform={Uri.EscapeDataString(platform)}&authRenewal=1";

        if (!string.IsNullOrWhiteSpace(conversationId))
        {
            query += $"&conversationId={Uri.EscapeDataString(conversationId)}";
        }

        var builder = new UriBuilder(apiUri)
        {
            Scheme = websocketScheme,
            Port = apiUri.IsDefaultPort ? -1 : apiUri.Port,
            Path = "/realtime",
            Query = query,
        };

        return builder.Uri;
    }
}
