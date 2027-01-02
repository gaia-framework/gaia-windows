using System.Text.Json;

namespace Gaia.Sdk.Code;

/// <summary>Capabilities advertised by the target server before sign-in.</summary>
public sealed record CodeDevicePolicy(bool Enabled, int IdleDays, bool AllowUntilRemoved);

public sealed record CodeDeviceEnrollment(string Id, string VerificationCode, DateTimeOffset ExpiresAt)
{
    public override string ToString() => "Code device approval pending";
}

public sealed record CodeDevice(string Id, DateTimeOffset ExpiresAt, string? State = null, string? Label = null,
    string? Platform = null, string? VerificationCode = null, DateTimeOffset? LastUsedAt = null,
    bool UntilRemoved = false, bool CanStayUntilRemoved = false)
{
    public override string ToString() => "Paired Code device";

    internal static bool ValidId(string? id) => id is { Length: 64 } &&
        id.All(c => char.IsAsciiHexDigit(c) && !char.IsAsciiLetterUpper(c));

    internal static bool ValidCode(string? code) => code is { Length: 6 } && code.All(char.IsAsciiDigit);
}

public sealed partial class CodeSessionsClient
{
    private const string PendingDevice = "pending";
    private sealed record DeviceList(CodeDevice[] Devices);

    public Task<CodeDevice[]> ListDevicesAsync(CancellationToken cancellationToken = default)
        => DevicesAsync(HttpMethod.Get, "", null, cancellationToken);

    public Task<CodeDevice[]> RemoveDeviceAsync(string id, CancellationToken cancellationToken = default)
    {
        if (!CodeDevice.ValidId(id)) throw new ArgumentException("Invalid device ID.", nameof(id));

        return DevicesAsync(HttpMethod.Post, "", new { id }, cancellationToken);
    }

    public Task<CodeDevice[]> ApproveDeviceAsync(CodeDevice device, bool untilRemoved = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (!CodeDevice.ValidId(device.Id) || device.State is not (PendingDevice or "trusted") ||
            device.State == PendingDevice && !CodeDevice.ValidCode(device.VerificationCode) ||
            untilRemoved && (device.State != PendingDevice || !device.CanStayUntilRemoved))
            throw new ArgumentException("Invalid approval request.", nameof(device));

        object request = device.State == PendingDevice
            ? new { device.Id, device.VerificationCode, untilRemoved }
            : new { device.Id };
        return DevicesAsync(HttpMethod.Post, "/approve", request, cancellationToken);
    }

    private async Task<CodeDevice[]> DevicesAsync(HttpMethod method, string path, object? body, CancellationToken token)
    {
        if (Paired) throw new InvalidOperationException("Manage devices from Assistant.");

        var list = await SendScopedAsync<DeviceList>(method, "/code/devices" + path, body, token,
            allowRefresh: method == HttpMethod.Get);
        if (list.Devices == null || list.Devices.Any(d => d == null || !CodeDevice.ValidId(d.Id) ||
            d.State == PendingDevice && !CodeDevice.ValidCode(d.VerificationCode)))
            throw new JsonException("Invalid Code device list.");

        return list.Devices;
    }
}
