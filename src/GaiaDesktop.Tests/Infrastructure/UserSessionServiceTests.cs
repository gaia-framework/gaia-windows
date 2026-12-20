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
    public async Task RemoteCloseAndLocalStopCancelQueuedPresenceBeforeReleasingTheSendGate()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = timeout.Token;
        using var listener = StartListener(out var address);
        using var service = CreateService(address);

        await service.EnsureStartedAsync();
        using var first = await AcceptAsync(listener, ct);
        var hello = await AssertHandshakeAsync(first, ct);
        await AssertQueuedPresenceCanceledAsync(service, () => first.CloseAsync(WebSocketCloseStatus.NormalClosure, "Restarting", ct), ct);

        using var second = await AcceptAsync(listener, ct);
        var nextHello = await AssertHandshakeAsync(second, ct);
        Assert.NotEqual(hello.GetProperty("sessionId").GetString(), nextHello.GetProperty("sessionId").GetString());
        Assert.Equal(UserSessionConnectionState.Open, service.ConnectionState);

        service.SetActiveConversation("new-chat");
        var update = await ReceivePayloadAsync(second, "presence.update", ct);
        Assert.Equal(nextHello.GetProperty("sessionId").GetString(), update.GetProperty("sessionId").GetString());
        Assert.Equal("new-chat", update.GetProperty("activeConversationId").GetString());
        Assert.Equal(2, update.GetProperty("seq").GetInt32());

        await AssertQueuedPresenceCanceledAsync(service, () => StopAsync(service, second, ct), ct);
    }

    [Fact]
    public async Task WindowChangesSendImmediatelyAndRepeatedInteractionIsThrottled()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = timeout.Token;
        using var listener = StartListener(out var address);
        using var service = CreateService(address);
        await service.EnsureStartedAsync();
        using var socket = await AcceptAsync(listener, ct);
        await AssertHandshakeAsync(socket, ct);

        service.SetWindowActive(false);
        var inactive = await ReceivePayloadAsync(socket, "presence.update", ct);
        Assert.Equal("inactive", inactive.GetProperty("appState").GetString());
        Assert.False(inactive.GetProperty("hasFocus").GetBoolean());

        // Advance past the interaction throttle without sleeping.
        typeof(UserSessionService).GetField("_lastPresenceUpdateAt", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(service, DateTimeOffset.MinValue);
        service.ReportInteraction();
        var interaction = await ReceivePayloadAsync(socket, "presence.update", ct);
        Assert.Equal(3, interaction.GetProperty("seq").GetInt32());
        service.ReportInteraction();
        service.SetWindowVisible(false);
        var hidden = await ReceivePayloadAsync(socket, "presence.update", ct);
        Assert.Equal("hidden", hidden.GetProperty("visibilityState").GetString());
        Assert.Equal(4, hidden.GetProperty("seq").GetInt32());

        await StopAsync(service, socket, ct);
    }

    private static async Task AssertQueuedPresenceCanceledAsync(UserSessionService service, Func<Task> disconnect, CancellationToken ct)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var gate = (SemaphoreSlim)typeof(UserSessionService).GetField("_sendGate", flags)!.GetValue(service)!;
        await gate.WaitAsync(ct);
        try
        {
            var queued = (Task)typeof(UserSessionService).GetMethod("SendPresenceChangeAsync", flags)!.Invoke(service, [true])!;
            Assert.False(queued.IsCompleted);
            await disconnect();
            await queued.WaitAsync(ct);
        }
        finally
        {
            gate.Release();
        }
    }

    private static async Task StopAsync(UserSessionService service, WebSocket socket, CancellationToken ct)
    {
        var stop = service.StopAsync();
        try
        {
            // Stop may close gracefully or abort an outstanding receive.
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Stopped", ct);
        }
        catch (WebSocketException) when (socket.State == WebSocketState.Aborted)
        {
            // Cancellation closed the transport before it could acknowledge the close.
        }

        await stop.WaitAsync(ct);
        Assert.Equal(UserSessionConnectionState.Closed, service.ConnectionState);
    }

    private static HttpListener StartListener(out string address)
    {
        using var port = new TcpListener(IPAddress.Loopback, 0);
        port.Start();
        address = $"http://localhost:{((IPEndPoint)port.LocalEndpoint).Port}/";
        port.Stop();
        var listener = new HttpListener();
        listener.Prefixes.Add(address);
        listener.Start();
        return listener;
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

    private static async Task<JsonElement> AssertHandshakeAsync(WebSocket socket, CancellationToken ct)
    {
        await ReceivePayloadAsync(socket, "user_events.subscribe", ct);
        return await ReceivePayloadAsync(socket, "presence.hello", ct);
    }

    private static async Task<JsonElement> ReceivePayloadAsync(WebSocket socket, string expected, CancellationToken ct)
    {
        var buffer = new byte[4096];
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
        return message.RootElement.GetProperty("payload").Clone();
    }
}
