using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    private static readonly string DeviceId = new('a', 64);

    [Theory]
    [InlineData(60, 30)]
    [InlineData(300, 150)]
    [InlineData(599, 299.5)]
    [InlineData(600, 300)]
    [InlineData(3600, 3300)]
    public void DeviceProofUsesHalfLifeWithFiveMinuteMaximumLead(int seconds, double dueSeconds)
    {
        var issued = DateTimeOffset.UnixEpoch;
        var due = CodeConnection.DeviceProofDueAt(issued, issued.AddSeconds(seconds));
        Assert.Equal(issued.AddSeconds(dueSeconds), due);
        Assert.True(issued.AddSeconds(3) < due);
        var replacement = CodeConnection.DeviceProofDueAt(due, due.AddSeconds(seconds));
        Assert.Equal(due.AddSeconds(dueSeconds), replacement);
    }

    [Fact]
    public async Task OnlyAssistantCanApproveAndVerifyWithExactFields()
    {
        var device = new CodeDevice(DeviceId, DateTimeOffset.UtcNow.AddMinutes(5), "pending", "PC", "windows", "012345",
            CanStayUntilRemoved: true);
        using var peer = new Peer(HttpStatusCode.OK, JsonSerializer.Serialize(new { devices = new[] { device } }, GaiaJson.Options));
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);
        var paired = new CodeSessionsClient(http, peer, peer, peer) { Paired = true };
        await Assert.ThrowsAsync<InvalidOperationException>(() => paired.ListDevicesAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => paired.ApproveDeviceAsync(device));
        await Assert.ThrowsAsync<InvalidOperationException>(() => paired.RemoveDeviceAsync(DeviceId));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ApproveDeviceAsync(device with { CanStayUntilRemoved = false }, true));
        Assert.Empty(peer.Requests);
        Assert.Equal(device, Assert.Single(await client.ListDevicesAsync()));
        await client.ApproveDeviceAsync(device, true);
        using var body = JsonDocument.Parse(peer.Requests[1].Body);
        Assert.Equal("012345", body.RootElement.GetProperty("verificationCode").GetString());
        Assert.True(body.RootElement.GetProperty("untilRemoved").GetBoolean());
        await client.ApproveDeviceAsync(device with { State = "trusted", VerificationCode = null });
        await client.RemoveDeviceAsync(DeviceId);
        Assert.Equal("/api/v1/code/devices/approve", peer.Requests[2].Path);
        Assert.Equal("/api/v1/code/devices", peer.Requests[3].Path);
        Assert.Equal(peer.Requests[2].Body, peer.Requests[3].Body);
        using var verify = JsonDocument.Parse(peer.Requests[2].Body);
        Assert.Equal("id", Assert.Single(verify.RootElement.EnumerateObject()).Name);
    }

    [Fact]
    public async Task UnconfirmedApprovalDoesNotReplayOrElevate()
    {
        using var peer = new Peer(HttpStatusCode.Unauthorized, "{}") { RefreshResult = "fixture" };
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);
        var error = await Assert.ThrowsAsync<GaiaApiException>(() =>
            client.ApproveDeviceAsync(new(DeviceId, DateTimeOffset.UtcNow.AddMinutes(5), "trusted")));
        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        Assert.Single(peer.Requests);
    }

    [Fact]
    public async Task RemovalReceiptIsBoundToDeviceAndPurpose()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var receipt = CodeConnection.PrepareRemoval(DeviceId, data => key.SignData(data, HashAlgorithmName.SHA256));
        var raw = Convert.FromBase64String(receipt.Signature.Replace('-', '+').Replace('_', '/') + "==");
        Assert.Equal(64, raw.Length);
        Assert.True(key.VerifyData(Encoding.UTF8.GetBytes($"GAIA-Code-forget-v1.{DeviceId}.offline"), raw, HashAlgorithmName.SHA256));
        Assert.False(key.VerifyData(Encoding.UTF8.GetBytes($"GAIA-Code-v1.{DeviceId}.offline"), raw, HashAlgorithmName.SHA256));
        Assert.DoesNotContain(receipt.Signature, receipt.ToString(), StringComparison.Ordinal);

        var endpoint = new Uri("http://insecure.invalid/api/v1");
        await Assert.ThrowsAsync<ArgumentException>(() => CodeConnection.DevicePolicyAsync(endpoint));
        await Assert.ThrowsAsync<ArgumentException>(() => CodeConnection.ForgetDeviceAsync(endpoint, receipt));
        await Assert.ThrowsAsync<ArgumentException>(() => CodeConnection.ResumeAsync(endpoint, DeviceId, _ => throw new InvalidOperationException()));
    }
}
