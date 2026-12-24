using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Gaia.Sdk.Code;

public enum WindowsAgentState : byte { Denied, Stopped, Connecting, Connected, Failed, CredentialsRequired, Retrying, Unavailable }

/// <summary>Local, read-only status for a tray process explicitly selected by the user. No agent operations or grants.</summary>
[SupportedOSPlatform("windows")]
public static class WindowsAgentStatus
{
    public static string Describe(WindowsAgentState state) => state switch
    {
        WindowsAgentState.CredentialsRequired => "Open the tray and choose Update device key.",
        WindowsAgentState.Retrying => "Reconnecting automatically…",
        WindowsAgentState.Denied => "Allow this app to check status in the tray, then try again.",
        WindowsAgentState.Unavailable => "Check the tray process ID and try again.",
        _ => state.ToString()
    };

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle, out uint id);

    public static Task<WindowsAgentState> ReadAsync(int processId, CancellationToken cancellationToken = default)
        => QueryAsync(processId, [1, 1], cancellationToken);

    // These methods cannot carry arbitrary paths, URLs, installer parameters or grants.
    public static async Task<bool> CanCheckUpdatesAsync(int processId, CancellationToken cancellationToken = default)
        => await QueryAsync(processId, [1, 4], cancellationToken).ConfigureAwait(false)
            is not (WindowsAgentState.Denied or WindowsAgentState.Unavailable);

    public static async Task<bool> RequestUpdateCheckAsync(int processId, CancellationToken cancellationToken = default)
        => await QueryAsync(processId, [1, 5], cancellationToken).ConfigureAwait(false)
            is not (WindowsAgentState.Denied or WindowsAgentState.Unavailable);

    public static string UpdateCheckResult(bool accepted) => accepted
        ? "Open the Local Agent tray to see the result. Nothing installs automatically."
        : "Couldn’t request a check. Confirm status access and the configured release folder in the tray.";

    private static byte[] Identity(Uri endpoint, Guid device)
        => System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            endpoint.AbsoluteUri.TrimEnd('/') + "|" + device.ToString("D")));

    public static Task<WindowsAgentState> CheckDeviceAsync(int processId, Uri endpoint, Guid device,
        CancellationToken cancellationToken = default)
        => QueryAsync(processId, [1, 3, .. Identity(endpoint, device)], cancellationToken);

    public static bool IsReserved(Uri endpoint, Guid device)
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(@"Local\Gaia.Agent.Device." + Convert.ToHexString(Identity(endpoint, device)),
                out var handle)) return false;
            handle.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException) { return true; }
    }

    private static async Task<WindowsAgentState> QueryAsync(int processId, byte[] query, CancellationToken cancellationToken)
    {
        if (processId <= 0) return WindowsAgentState.Unavailable;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            using var server = Process.GetProcessById(processId);
            _ = server.SafeHandle;
            if (server.ProcessName != "Gaia.Agent.Tray") return WindowsAgentState.Unavailable;

            await using var pipe = new NamedPipeClientStream(".", "GAIA.LocalStatus." + processId,
                PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
                System.Security.Principal.TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(2200, timeout.Token).ConfigureAwait(false);
            if (server.HasExited || !GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var pid) || pid != processId)
                return WindowsAgentState.Unavailable;

            await pipe.WriteAsync(query, timeout.Token).ConfigureAwait(false);
            byte[] reply = new byte[2];
            await pipe.ReadExactlyAsync(reply, timeout.Token).ConfigureAwait(false);
            return reply[0] == 1 && reply[1] <= (byte)WindowsAgentState.Retrying
                ? (WindowsAgentState)reply[1] : WindowsAgentState.Unavailable;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException or
            IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return WindowsAgentState.Unavailable;
        }
    }
}
