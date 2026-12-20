using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Text.Json;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Services.Session;
using GaiaDesktop.Shared.Models.Session;
using GaiaDesktop.Shared.Services.Authentication;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Notifications;
using Stub = GaiaDesktop.Tests.ChatImageDraftSettingsTests.InterfaceStub;

namespace GaiaDesktop.Tests.Infrastructure;

public sealed class UserSessionServiceTests
{
    [Fact]
    public async Task RemoteCloseStopsPendingHeartbeatBeforeReconnectAndLocalStop()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = timeout.Token;
        using var port = new TcpListener(IPAddress.Loopback, 0);
        port.Start();
        var address = $"http://localhost:{((IPEndPoint)port.LocalEndpoint).Port}/";
        port.Stop();
        using var listener = new HttpListener();
        listener.Prefixes.Add(address);
        listener.Start();
        using var service = CreateService(address);

        await service.EnsureStartedAsync();
        using var first = await AcceptAsync(listener, ct);
        await AssertHandshakeAsync(first, ct);
        await first.CloseAsync(WebSocketCloseStatus.NormalClosure, "Restarting", ct);

        using var second = await AcceptAsync(listener, ct);
        await AssertHandshakeAsync(second, ct);
        Assert.Equal(UserSessionConnectionState.Open, service.ConnectionState);

        var stop = service.StopAsync();
        try
        {
            // Stop may close gracefully or abort an outstanding receive.
            await second.CloseAsync(WebSocketCloseStatus.NormalClosure, "Stopped", ct);
        }
        catch (WebSocketException) when (second.State == WebSocketState.Aborted)
        {
            // Cancellation closed the transport before it could acknowledge the close.
        }

        await stop.WaitAsync(ct);
        Assert.Equal(UserSessionConnectionState.Closed, service.ConnectionState);
    }

    private static UserSessionService CreateService(string address)
    {
        var settings = DispatchProxy.Create<IAppSettingsService, Stub>();
        ((Stub)settings).Handler = (_, _) => address;
        var tokens = DispatchProxy.Create<ITokenStorageService, Stub>();
        ((Stub)tokens).Handler = (_, _) => "loopback";

        return new UserSessionService(settings, tokens, DispatchProxy.Create<IUserSettingsService, Stub>(),
            DispatchProxy.Create<IConversationService, Stub>(), DispatchProxy.Create<IEventAggregator, Stub>(),
            DispatchProxy.Create<INotificationService, Stub>(), DispatchProxy.Create<ILoggerService, Stub>());
    }

    private static async Task<WebSocket> AcceptAsync(HttpListener listener, CancellationToken ct)
    {
        var request = await listener.GetContextAsync().WaitAsync(ct);

        return (await request.AcceptWebSocketAsync(null).WaitAsync(ct)).WebSocket;
    }

    private static async Task AssertHandshakeAsync(WebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[4096];

        foreach (var expected in new[] { "user_events.subscribe", "presence.hello" })
        {
            var count = 0;
            ValueWebSocketReceiveResult result;

            do
            {
                result = await socket.ReceiveAsync(buffer.AsMemory(count), ct);
                Assert.Equal(WebSocketMessageType.Text, result.MessageType);
                count += result.Count;
                Assert.True(count < buffer.Length);
            }
            while (!result.EndOfMessage);

            using var message = JsonDocument.Parse(buffer.AsMemory(0, count));
            Assert.Equal(expected, message.RootElement.GetProperty("type").GetString());
        }
    }
}
