namespace GaiaDesktop.Shared.Services.ConnectedDevices
{
    using Gaia.Sdk.Contracts.Models.ConnectedDevices;

    public enum LocalAgentProcessState
    {
        Unavailable,
        Stopped,
        Starting,
        Running,
        Reconnecting,
        Stopping,
        Error,
    }

    public enum LocalAgentProcessReason
    {
        Normal,
        AuthFailed,
        AuthMissing,
        BackendUnreachable,
        SessionVerificationFailed,
        SessionExpired,
        WebSocketError,
        WebSocketClosed,
        DeviceRevoked,
        PermissionDenied,
        HeartbeatFailed,
        MalformedMessage,
        ActionFailed,
        HelperMissing,
        ProcessStartFailed,
        ProcessExited,
        StartupTaskUnavailable,
        Unknown,
    }

    public enum LocalAgentProcessSeverity
    {
        Info,
        Warning,
        Error,
    }

    public sealed class LocalAgentStartOptions
    {
        public string AccessMode { get; set; } = "UserProfile";
        public string? SelectedRoot { get; set; }
        public bool AllowRead { get; set; } = true;
        public bool AllowWrite { get; set; } = true;
        public bool AllowShell { get; set; } = true;
        public bool AllowGui { get; set; } = true;
    }

    public sealed class LocalAgentStartResult
    {
        public bool Success { get; init; }
        public string Message { get; init; } = string.Empty;
    }

    public sealed class LocalAgentProcessStateChangedEventArgs : EventArgs
    {
        public LocalAgentProcessStateChangedEventArgs(
            LocalAgentProcessState state,
            string? message,
            LocalAgentProcessReason reason = LocalAgentProcessReason.Normal,
            LocalAgentProcessSeverity severity = LocalAgentProcessSeverity.Info,
            IReadOnlyDictionary<string, string>? details = null)
        {
            State = state;
            Message = message;
            Reason = reason;
            Severity = severity;
            Details = details;
        }

        public LocalAgentProcessState State { get; }
        public string? Message { get; }
        public LocalAgentProcessReason Reason { get; }
        public LocalAgentProcessSeverity Severity { get; }
        public IReadOnlyDictionary<string, string>? Details { get; }
    }

    public sealed class LocalAgentDeviceRegisteredEventArgs : EventArgs
    {
        public LocalAgentDeviceRegisteredEventArgs(string deviceId)
        {
            DeviceId = deviceId;
        }

        public string DeviceId { get; }
    }

    public interface ILocalAgentProcessService
    {
        event EventHandler<LocalAgentProcessStateChangedEventArgs>? StateChanged;
        event EventHandler<LocalAgentDeviceRegisteredEventArgs>? DeviceRegistered;

        LocalAgentProcessState State { get; }
        string ExpectedExecutablePath { get; }
        bool IsAvailable { get; }
        bool IsRunning { get; }

        Task<(System.Uri Endpoint, System.Guid Device)?> GetTransferDeviceAsync(bool requireOnline,
            CancellationToken cancellationToken = default) => Task.FromResult<(System.Uri, System.Guid)?>(null);
        void SyncStateFromDevices(IReadOnlyList<ConnectedDevice> devices);
        Task<LocalAgentStartResult> StartAsync(LocalAgentStartOptions options, CancellationToken cancellationToken = default);
        Task StopAsync(CancellationToken cancellationToken = default);
    }
}
