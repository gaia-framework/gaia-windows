using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Code;

/// <summary>The signed receipt only permits revocation of the named device on the enrolled server.</summary>
public sealed record CodeForgetReceipt(string Id, string Signature)
{
    public override string ToString() => "Code device removal request";
}

public sealed partial class CodeConnection
{
    private sealed record Challenge([property: System.Text.Json.Serialization.JsonPropertyName("challenge")] string Value)
    {
        public override string ToString() => "Code device challenge";
    }

    private readonly Lock lifetime = new();
    private readonly SemaphoreSlim proof = new(1, 1);
    private volatile bool disposed;
    private string? trustedId;
    private Func<byte[], byte[]>? sign;

    public bool IsTrusted => trustedId != null;

    /// <summary>Earliest automatic proof during active use. Temporary pairings have no device proof.</summary>
    public DateTimeOffset? DeviceRefreshAt => identity.Access.DeviceRefreshAt;

    internal static DateTimeOffset DeviceProofDueAt(DateTimeOffset receivedAt, DateTimeOffset expiresAt)
    {
        // Fix the threshold at receipt. Recomputing half the remaining lifetime on every poll
        // would keep moving the deadline until the instant of expiry.
        if (expiresAt <= receivedAt) return expiresAt;
        var halfLife = (expiresAt - receivedAt) / 2;
        var window = TimeSpan.FromMinutes(5);
        return expiresAt - (halfLife < window ? halfLife : window);
    }

    public static async Task<CodeDevicePolicy> DevicePolicyAsync(Uri endpoint, CancellationToken cancellationToken = default)
    {
        using var transport = CreateTransport(endpoint);
        var address = endpoint.AbsoluteUri.TrimEnd('/') + "/code/devices/policy";
        var policy = await transport.GetFromJsonAsync<CodeDevicePolicy>(address, GaiaJson.Options, cancellationToken);
        if (policy == null || policy.Enabled && policy.IdleDays <= 0)
            throw new JsonException("Invalid device policy.");

        return policy;
    }

    public async Task<CodeDeviceEnrollment> EnrollDeviceAsync(byte[] publicKey, string label,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(publicKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        if (IsTrusted) throw new InvalidOperationException("Use a temporary pairing for enrollment.");
        if (label.Length > 60 || label.Any(char.IsControl)) throw new ArgumentException("Invalid PC name.", nameof(label));
        if (publicKey.Length != 65 || publicKey[0] != 4) throw new ArgumentException("Use a P-256 public key.", nameof(publicKey));

        var entry = await Sessions.ReadWorkspaceAsync<CodeDeviceEnrollment>(HttpMethod.Post, "/code/devices/enroll",
            new { publicKey = Encode(publicKey), platform = "windows", label }, cancellationToken);
        if (!CodeDevice.ValidId(entry.Id) || !CodeDevice.ValidCode(entry.VerificationCode) ||
            entry.ExpiresAt <= DateTimeOffset.UtcNow) throw new JsonException("Invalid enrollment.");

        return entry;
    }

    /// <summary>Sign the UTF-8 challenge using P-256, SHA-256 and the 64-byte IEEE P1363 signature format.</summary>
    public static async Task<CodeConnection> ResumeAsync(Uri endpoint, string id, Func<byte[], byte[]> signer,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(signer);
        var transport = CreateTransport(endpoint);
        try
        {
            var address = endpoint.AbsoluteUri.TrimEnd('/');
            var ticket = await ProveAsync(transport, address, id, signer, cancellationToken).ConfigureAwait(false);
            return new CodeConnection(transport, address, ticket) { trustedId = id, sign = signer };
        }
        catch
        {
            transport.Dispose();
            throw;
        }
    }

    /// <summary>Coalesce proof requests. No workspace operation is replayed, including after a 401.</summary>
    public async Task RefreshDeviceAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        if (trustedId == null || sign == null) throw new InvalidOperationException("Trusted device required.");
        var old = identity.Access;
        await proof.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!ReferenceEquals(old, identity.Access) || !force && old.DeviceRefreshAt > DateTimeOffset.UtcNow)
                return;

            var next = await ProveAsync(http, identity.ApiBaseUrl, trustedId, sign, cancellationToken).ConfigureAwait(false);
            lock (lifetime)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                cancellationToken.ThrowIfCancellationRequested();
                identity.Update(next);
            }
        }
        finally
        {
            proof.Release();
        }
    }

    public static CodeForgetReceipt PrepareRemoval(string id, Func<byte[], byte[]> signer)
    {
        ArgumentNullException.ThrowIfNull(signer);
        if (!CodeDevice.ValidId(id)) throw new ArgumentException("Invalid device ID.", nameof(id));

        return new(id, Signature(signer, RemovalText(id)));
    }

    public static async Task ForgetDeviceAsync(Uri endpoint, CodeForgetReceipt receipt,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        if (!CodeDevice.ValidId(receipt.Id)) throw new ArgumentException("Invalid device ID.", nameof(receipt));

        using var transport = CreateTransport(endpoint);
        using var response = await transport.PostAsJsonAsync(endpoint.AbsoluteUri.TrimEnd('/') + "/code/devices/forget",
            new { receipt.Id, challenge = RemovalText(receipt.Id), receipt.Signature }, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.Unauthorized) response.EnsureSuccessStatusCode();
    }

    private static string RemovalText(string id) => $"GAIA-Code-forget-v1.{id}.offline";

    private static async Task<Exchange> ProveAsync(HttpClient transport, string address, string id,
        Func<byte[], byte[]> signer, CancellationToken token)
    {
        if (!CodeDevice.ValidId(id)) throw new ArgumentException("Invalid device ID.", nameof(id));
        var url = address + "/code/devices/";
        var canRetryChallenge = true;
        while (true)
        {
            using var request = await transport.PostAsJsonAsync(url + "challenge", new { id }, token).ConfigureAwait(false);
            request.EnsureSuccessStatusCode();
            var data = await request.Content.ReadFromJsonAsync<Challenge>(GaiaJson.Options, token).ConfigureAwait(false);
            var challenge = data?.Value;
            var prefix = $"GAIA-Code-v1.{id}.";
            if (challenge == null || challenge.Length > 512 || challenge.Length <= prefix.Length ||
                !challenge.StartsWith(prefix, StringComparison.Ordinal) ||
                !challenge.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
                throw new JsonException("Unexpected device challenge.");

            token.ThrowIfCancellationRequested();
            var signature = Signature(signer, challenge);
            using var response = await transport.PostAsJsonAsync(url + "resume", new { id, challenge, signature }, token).ConfigureAwait(false);
            if (canRetryChallenge && response.StatusCode == HttpStatusCode.Conflict)
            {
                canRetryChallenge = false;
                continue;
            }

            var ticket = await ReadTicketAsync(response, token).ConfigureAwait(false);
            return ticket with
            {
                Renewable = false,
                DeviceRefreshAt = DeviceProofDueAt(DateTimeOffset.UtcNow, ticket.ExpiresAt)
            };
        }
    }

    private static string Signature(Func<byte[], byte[]> signer, string challenge)
    {
        var signature = signer(Encoding.UTF8.GetBytes(challenge));
        if (signature is not { Length: 64 }) throw new InvalidOperationException("Expected a raw P-256 signature.");
        return Encode(signature);
    }

    private static string Encode(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
