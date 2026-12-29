using System.Text.Json;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Authentication;
/// <summary>One connection's negotiated authorization. Proofs are memory-only and never application credentials.</summary>
public sealed class WebSocketRenewalClient : IDisposable
{
    public sealed class Grant
    {
        public required string Proof { get; init; }

        public required long ExpiresAt { get; init; }
    }

    private sealed class Challenge
    {
        public required string ConnectionId, Proof;
        public required long Revision, ExpiresAt;
    }

    private sealed class Pending
    {
        public required string Id;
        public required Grant Grant;
        public int Deliveries;
    }

    private readonly object gate = new();
    private readonly SemaphoreSlim wake = new(0, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly Func<string, CancellationToken, Task<Grant>> exchange;
    private readonly Func<object, CancellationToken, Task> send;
    private readonly Action failed;
    private readonly IGaiaAuthorizationNotifications? authority;
    private readonly long ownerGeneration;
    private readonly TimeSpan acknowledgmentDelay, retryDelay;
    private CancellationTokenSource? deadline;
    private Challenge? current;
    private Pending? pending;
    private long nextAction = long.MaxValue;
    private int failures;
    private bool disposed;

    internal Task WorkerCompletion { get; }

    public WebSocketRenewalClient(
        Func<string, CancellationToken, Task<Grant>> exchange,
        Func<object, CancellationToken, Task> send,
        Action failed,
        IGaiaAuthorizationNotifications? authority = null,
        long? ownerGeneration = null,
        TimeSpan? acknowledgmentDelay = null,
        TimeSpan? retryDelay = null)
    {
        this.exchange = exchange;
        this.send = send;
        this.failed = failed;
        this.authority = authority;
        this.ownerGeneration = ownerGeneration ?? authority?.AuthorizationGeneration ?? 0;
        this.acknowledgmentDelay = acknowledgmentDelay ?? TimeSpan.FromSeconds(3);
        this.retryDelay = retryDelay ?? TimeSpan.FromSeconds(2);

        WorkerCompletion = RunAsync();

        if (authority != null)
            authority.AuthorizationChanged += CredentialsChanged;

        if (authority != null && authority.AuthorizationGeneration != this.ownerGeneration)
            Fail();
    }

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public bool Consume(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String || type.GetString() is not ("connection.auth.challenge" or "connection.auth.renewed"))
            return false;

        lock (gate)
        {
            if (disposed)
                return true;

            Challenge? challenge;

            try
            {
                challenge = Read(value);
            }
            catch (InvalidOperationException)
            {
                challenge = null;
            }

            if (challenge == null)
            {
                Fail();

                return true;
            }

            if (type.GetString() == "connection.auth.challenge")
            {
                if (current == null)
                    Accept(challenge);
            }
            else if (pending != null && current != null && value.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && id.GetString() == pending.Id && challenge.ConnectionId == current.ConnectionId && challenge.Revision == current.Revision + 1 && challenge.ExpiresAt > current.ExpiresAt)
            {
                pending = null;
                failures = 0;
                Accept(challenge);
            }
        }

        return true;
    }

    private static Challenge? Read(JsonElement value)
    {
        if (!value.TryGetProperty("payload", out var p) || p.ValueKind != JsonValueKind.Object || !p.TryGetProperty("connectionId", out var id) || id.ValueKind != JsonValueKind.String || id.GetString()?.Length is not (> 0 and <= 128) || !p.TryGetProperty("challenge", out var proof) || proof.ValueKind != JsonValueKind.String || proof.GetString()?.Length is not (> 0 and <= 12000) || !p.TryGetProperty("revision", out var revision) || !revision.TryGetInt64(out var rev) || rev < 0 || rev > 9007199254740991 || !p.TryGetProperty("expiresAt", out var expiry) || !expiry.TryGetInt64(out var expires) || expires <= 0 || expires > Now + (long)TimeSpan.FromDays(30).TotalMilliseconds)
            return null;

        return new()
        {
            ConnectionId = id.GetString()!,
            Proof = proof.GetString()!,
            Revision = rev,
            ExpiresAt = expires
        };
    }

    private void Accept(Challenge value)
    {
        current = value;
        deadline?.Cancel();
        deadline?.Dispose();
        deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);

        var remaining = value.ExpiresAt - Now;

        if (remaining <= 0)
        {
            Fail();

            return;
        }

        // Authorization expiry is independent of HTTP, acknowledgments and the ordered sender.
        _ = ExpireAsync(value, deadline.Token);
        nextAction = Now + Math.Max(1, remaining - Math.Min(60000, remaining / 5));
        Signal();
    }

    private async Task ExpireAsync(Challenge expected, CancellationToken token)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(1, expected.ExpiresAt - Now)), token);
            lock (gate)
            {
                if (ReferenceEquals(current, expected) && !token.IsCancellationRequested)
                    Fail();
            }
        }
        catch (OperationCanceledException)
        {
            // Renewal or shutdown disarms the old expiry timer.
        }
    }

    public void CredentialsChanged()
    {
        lock (gate)
        {
            if (disposed)
                return;

            if (authority != null && authority.AuthorizationGeneration != ownerGeneration)
            {
                Fail();

                return;
            }

            if (current != null && pending == null)
            {
                nextAction = Now;
                Signal();
            }
        }
    }

    private void Signal()
    {
        if (wake.CurrentCount == 0)
            wake.Release();
    }

    private async Task RunAsync()
    {
        try
        {
            while (!lifetime.IsCancellationRequested)
            {
                Challenge? captured;
                Pending? delivery;
                long due;
                lock (gate)
                {
                    captured = current;
                    delivery = pending;
                    due = nextAction;
                }

                if (captured == null)
                {
                    await wake.WaitAsync(lifetime.Token);
                    continue;
                }

                if (due > Now)
                {
                    await wake.WaitAsync(TimeSpan.FromMilliseconds(Math.Min(int.MaxValue, due - Now)), lifetime.Token);
                    continue;
                }

                if (delivery == null)
                    await ExchangeAsync(captured);
                else
                    await DeliverAsync(delivery);
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            // Stopping the client cancels outstanding deliveries.
        }
        catch
        {
            Fail();
        }
    }

    private async Task ExchangeAsync(Challenge captured)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));

        try
        {
            var proof = await exchange(captured.Proof, timeout.Token).WaitAsync(timeout.Token);
            lock (gate)
            {
                if (disposed || !ReferenceEquals(current, captured))
                    return;

                if (proof == null || string.IsNullOrEmpty(proof.Proof) || proof.Proof.Length > 12000 || proof.ExpiresAt <= Now)
                    throw new InvalidDataException("Invalid renewal response.");

                pending = new()
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Grant = proof
                };
                nextAction = Now;
            }
        }
        catch
        {
            lock (gate)
            {
                if (disposed || !ReferenceEquals(current, captured))
                    return;

                if (++failures >= 3)
                    Fail();
                else
                    nextAction = Now + (long)retryDelay.TotalMilliseconds;
            }
        }
    }

    private async Task DeliverAsync(Pending delivery)
    {
        lock (gate)
        {
            if (disposed || !ReferenceEquals(pending, delivery))
                return;

            if (delivery.Grant.ExpiresAt <= Now || delivery.Deliveries >= 3)
            {
                Fail();

                return;
            }

            delivery.Deliveries++;
        }

        try
        {
            await send(new { type = "connection.auth.renew", id = delivery.Id, payload = new { grant = delivery.Grant.Proof } }, lifetime.Token);
        }
        catch
        {
            if (!lifetime.IsCancellationRequested)
                Fail();

            return;
        }

        lock (gate)
        {
            if (!disposed && ReferenceEquals(pending, delivery))
                nextAction = Now + (long)acknowledgmentDelay.TotalMilliseconds;
        }
    }

    private void Fail()
    {
        lock (gate)
        {
            if (disposed)
                return;

            Dispose();
        }

        try
        {
            failed();
        }
        catch
        {
            // Failure notification is best effort. A listener cannot recover the failed socket.
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
                return;

            disposed = true;
            try
            {
                lifetime.Cancel();
            }
            finally
            {
                deadline?.Dispose();

                if (authority != null)
                    authority.AuthorizationChanged -= CredentialsChanged;

                current = null;
                pending = null;
                // A send callback can dispose its own client. Never block it waiting for the worker.
                _ = DisposeAfterWorkerAsync();
            }
        }
    }

    private async Task DisposeAfterWorkerAsync()
    {
        try
        {
            await WorkerCompletion.ConfigureAwait(false);
        }
        finally
        {
            lifetime.Dispose();
            wake.Dispose();
        }
    }
}
