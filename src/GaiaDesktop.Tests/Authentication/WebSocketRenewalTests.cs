using System.Collections.Concurrent;
using System.Text.Json;
using Gaia.Sdk.Authentication;
using Gaia.Sdk.Core;

namespace GaiaDesktop.Tests;

public sealed class WebSocketRenewalTests
{
    [Fact]
    public async Task UnnegotiatedSocketDoesNotRequestCredentials()
    {
        var calls = 0;
        using var client = new WebSocketRenewalClient((_, _) =>
        {
            calls++;

            return Task.FromResult(Proof());
        }, (_, _) => Task.CompletedTask, () => Assert.Fail());

        Assert.False(client.Consume(JsonSerializer.SerializeToElement(new
        {
            type = "voice.session.ready"
        })));

        client.CredentialsChanged();
        await Task.Delay(50);

        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task TwoExpiryCyclesReplaceAuthorizationWithoutFailingTheConnection()
    {
        var renewed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        var failed = false;
        // Exercise automatic renewal without a 36 ms scheduling margin on loaded CI runners.
        var expiry = Now + 1500;
        WebSocketRenewalClient client = null!;

        using (client = new((_, _) => Task.FromResult(Proof()), (message, _) =>
        {
            var frame = JsonSerializer.SerializeToElement(message);
            var cycle = Interlocked.Increment(ref count);

            expiry += 2000;
            client.Consume(Event("connection.auth.renewed", cycle, expiry, frame.GetProperty("id").GetString()));

            if (cycle == 2)
            {
                // End this two-cycle fixture at its acknowledged boundary, before the
                // awaiting test can be delayed behind other hosted test continuations.
                client.Dispose();
                renewed.TrySetResult();
            }

            return Task.CompletedTask;
        }, () => failed = true))
        {
            client.Consume(Event("connection.auth.challenge", 0, expiry));
            await renewed.Task.WaitAsync(TimeSpan.FromSeconds(6));

            Assert.False(failed);
            Assert.Equal(2, count);
        }
    }

    [Fact]
    public async Task DisposingDuringExchangeCancelsTheRequestAndIgnoresLateGrants()
    {
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<WebSocketRenewalClient.Grant>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sends = 0;
        var failures = 0;
        using var client = new WebSocketRenewalClient((_, token) =>
        {
            started.TrySetResult(token);
            return response.Task;
        }, (_, _) =>
        {
            Interlocked.Increment(ref sends);
            return Task.CompletedTask;
        }, () => Interlocked.Increment(ref failures));

        client.Consume(Event("connection.auth.challenge", 0, Now + 30000));
        client.CredentialsChanged();
        var request = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        client.Dispose();
        Assert.True(request.IsCancellationRequested);
        response.SetResult(Proof());
        client.CredentialsChanged();
        Assert.True(client.Consume(Event("connection.auth.challenge", 1, Now + 60000)));
        await client.WorkerCompletion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, sends);
        Assert.Equal(0, failures);
    }

    [Fact]
    public async Task DisposingDuringSendKeepsTheWaitHandleUsableUntilTheSenderExits()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failures = 0;
        using var client = new WebSocketRenewalClient((_, _) => Task.FromResult(Proof()), (_, token) =>
        {
            started.TrySetResult(token);
            return release.Task.WaitAsync(timeout.Token);
        }, () => Interlocked.Increment(ref failures));

        client.Consume(Event("connection.auth.challenge", 0, Now + 30000));
        client.CredentialsChanged();
        var sending = await started.Task.WaitAsync(timeout.Token);
        var handle = sending.WaitHandle.SafeWaitHandle;

        try
        {
            client.Dispose();
            Assert.True(sending.IsCancellationRequested);
            Assert.False(handle.IsClosed);
        }
        finally
        {
            release.TrySetResult();
        }

        // The worker finishes asynchronously after the sender returns.
        while (!handle.IsClosed)
            await Task.Delay(10, timeout.Token);

        Assert.Equal(0, failures);
    }

    [Fact]
    public async Task LostAcknowledgmentRetriesExactlyTheSameGrantAndCommand()
    {
        var frames = new ConcurrentQueue<string>();
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        using var client = new WebSocketRenewalClient((_, _) =>
        {
            calls++;

            return Task.FromResult(Proof());
        }, (frame, _) =>
        {
            frames.Enqueue(JsonSerializer.Serialize(frame));

            return Task.CompletedTask;
        }, () => stopped.TrySetResult(), acknowledgmentDelay: TimeSpan.FromMilliseconds(15));

        client.Consume(Event("connection.auth.challenge", 0, Now + 3000));
        client.CredentialsChanged();
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(3, frames.Count);
        Assert.Single(frames.Distinct());
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task AbsoluteExpiryWinsOverAHungExchangeAndLateResponse()
    {
        var response = new TaskCompletionSource<WebSocketRenewalClient.Grant>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sends = 0;
        using var client = new WebSocketRenewalClient((_, _) => response.Task, (_, _) =>
        {
            sends++;

            return Task.CompletedTask;
        }, () => stopped.TrySetResult());

        client.Consume(Event("connection.auth.challenge", 0, Now + 90));
        client.CredentialsChanged();
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(2));
        response.SetResult(Proof());
        await Task.Delay(30);

        Assert.Equal(0, sends);
    }

    [Theory]
    [InlineData(1500, 10000, 1)] // Original challenge expires before a retry.
    [InlineData(30000, 25, 3)]   // Retries exhaust first.
    public async Task StaleOrForeignAcknowledgmentCannotExtendAuthority(
        int challengeLifetimeMs, int acknowledgmentDelayMs, int expectedAttempts)
    {
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = new ConcurrentQueue<string>();
        WebSocketRenewalClient client = null!;

        using (client = new((_, _) => Task.FromResult(Proof()), (message, _) =>
        {
            var id = JsonSerializer.SerializeToElement(message).GetProperty("id").GetString()!;

            client.Consume(Event("connection.auth.renewed", 1, Now + 60000, id, "foreign"));
            client.Consume(Event("connection.auth.renewed", 1, Now + 60000, "wrong-command"));
            attempts.Enqueue(id);

            return Task.CompletedTask;
        }, () => stopped.TrySetResult(), acknowledgmentDelay: TimeSpan.FromMilliseconds(acknowledgmentDelayMs)))
        {
            // Accepting either acknowledgment would extend the deadline and clear the pending command.
            client.Consume(Event("connection.auth.challenge", 0, Now + challengeLifetimeMs));
            client.CredentialsChanged();
            await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(expectedAttempts, attempts.Count);
            Assert.Single(attempts.Distinct());
        }
    }

    [Fact]
    public async Task LogoutDuringExchangeAndAnAccountChangeBeforeConstructionFenceLateWork()
    {
        var state = new Authority();
        var response = new TaskCompletionSource<WebSocketRenewalClient.Grant>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sends = 0;
        var failures = 0;
        using var client = new WebSocketRenewalClient((_, _) => response.Task, (_, _) =>
        {
            sends++;

            return Task.CompletedTask;
        }, () => failures++, state);

        client.Consume(Event("connection.auth.challenge", 0, Now + 1000));
        client.CredentialsChanged();
        state.Logout();
        response.SetResult(Proof());
        await Task.Delay(30);

        Assert.Equal(1, failures);
        Assert.Equal(0, sends);

        using var stale = new WebSocketRenewalClient((_, _) => Task.FromResult(Proof()), (_, _) => Task.CompletedTask, () => failures++, state, ownerGeneration: 0);

        Assert.Equal(2, failures);
    }

    [Fact]
    public void MalformedNegotiatedFramesFailClosedWhileUnknownEventsRemainCompatible()
    {
        var failures = 0;
        using var client = new WebSocketRenewalClient((_, _) => Task.FromResult(Proof()), (_, _) => Task.CompletedTask, () => failures++);

        Assert.False(client.Consume(JsonSerializer.SerializeToElement(0)));
        Assert.True(client.Consume(JsonSerializer.SerializeToElement(new
        {
            type = "connection.auth.challenge",
            payload = new
            {
                connectionId = "c",
                challenge = "proof",
                revision = "bad",
                expiresAt = Now + 1000
            }
        })));
        Assert.Equal(1, failures);
    }

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private static WebSocketRenewalClient.Grant Proof() => new()
    {
        Proof = "ephemeral-proof",
        ExpiresAt = Now + 2000
    };

    private static JsonElement Event(
        string type,
        int revision,
        long expiresAt,
        string? id = null,
        string connectionId = "connection") => JsonSerializer.SerializeToElement(new
        {
            type,
            id,
            payload = new
            {
                connectionId,
                revision,
                expiresAt,
                challenge = "challenge"
            }
        });

    private sealed class Authority : IGaiaAuthorizationNotifications
    {
        public long AuthorizationGeneration { get; private set; }

        public event Action? AuthorizationChanged;

        public void Logout()
        {
            AuthorizationGeneration++;
            AuthorizationChanged?.Invoke();
        }
    }
}
