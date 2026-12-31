using Gaia.Sdk.Contracts.Models.ConnectedDevices;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Services.Auth;
using GaiaDesktop.Shared.Services.Authentication;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.ConnectedDevices;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Win32Exception = global::System.ComponentModel.Win32Exception;

namespace GaiaDesktop.Services.WinUI.ConnectedDevices
{
    public sealed class LocalAgentProcessService : ILocalAgentProcessService, IDisposable
    {
        private const string AlreadyRunningMessage = "Local Agent is already running.";
        private const string StoppedMessage = "Local Agent stopped.";

        private const string MissingRuntimeMessage = "Local Agent is not available in this desktop build. The required local runtime was not found. See the project documentation for setup or install a full GAIA Desktop package.";
        private const string DesktopLocalAgentLabelPrefix = "GAIA Desktop local agent on ";
        private const string LifecycleEventPrefix = "LOCAL_AGENT_LIFECYCLE ";
        private static readonly Regex RegisteredDeviceRegex = new(@"Local agent registered connected device (?<deviceId>[0-9a-fA-F-]+)", RegexOptions.NonBacktracking);

        private readonly IConnectedDevicesService _connectedDevicesService;
        private readonly IAppSettingsService _appSettingsService;
        private readonly IUserSettingsService _userSettingsService;
        private readonly ITokenStorageService _tokenStorageService;
        private readonly IAuthService _authService;
        private readonly ILoggerService _loggerService;
        private readonly object _syncRoot = new();

        private Process? _process;
        private LocalAgentProcessState _state;
        private string? _stateMessage;
        private string? _activeDeviceId;
        private string? _currentUserDeviceKey;
        private LocalAgentStartOptions? _lastStartOptions;
        private CancellationTokenSource? _reconnectCts;
        private int _reconnectAttempt;
        private LocalAgentProcessReason _lastReason = LocalAgentProcessReason.Normal;
        private bool _isReconnectStart;
        private bool _stopRequested;

        public LocalAgentProcessService(
            IConnectedDevicesService connectedDevicesService,
            IAppSettingsService appSettingsService,
            IUserSettingsService userSettingsService,
            ITokenStorageService tokenStorageService,
            IAuthService authService,
            ILoggerService loggerService)
        {
            _connectedDevicesService = connectedDevicesService;
            _appSettingsService = appSettingsService;
            _userSettingsService = userSettingsService;
            _tokenStorageService = tokenStorageService;
            _authService = authService;
            _loggerService = loggerService;
            _state = File.Exists(ExpectedExecutablePath) ? LocalAgentProcessState.Stopped : LocalAgentProcessState.Unavailable;
        }

        public event EventHandler<LocalAgentProcessStateChangedEventArgs>? StateChanged;
        public event EventHandler<LocalAgentDeviceRegisteredEventArgs>? DeviceRegistered;

        public LocalAgentProcessState State
        {
            get
            {
                lock (_syncRoot)
                {
                    return _state;
                }
            }
        }

        public string ExpectedExecutablePath => Path.Combine(AppContext.BaseDirectory, "Agents", "gaia-local-agent.exe");

        public bool IsAvailable => File.Exists(ExpectedExecutablePath);

        public bool IsRunning
        {
            get
            {
                lock (_syncRoot)
                {
                    return _state == LocalAgentProcessState.Running
                        || _state == LocalAgentProcessState.Reconnecting
                        || (_process != null && !HasProcessExited(_process));
                }
            }
        }

        public async Task<(Uri Endpoint, Guid Device)?> GetTransferDeviceAsync(bool requireOnline,
            CancellationToken cancellationToken = default)
        {
            var subject = TryGetUserDeviceKey(_tokenStorageService.GetToken());
            if (subject == null || !ReadStoredDeviceIdsByUser().TryGetValue(subject, out var stored)
                || !Guid.TryParse(stored, out var id) || !Uri.TryCreate(_appSettingsService.ApiBaseUrl, UriKind.Absolute, out var endpoint))
                return null;
            var devices = await _connectedDevicesService.ListDevicesAsync(cancellationToken);
            lock (_syncRoot)
            {
                if (_process != null && !HasProcessExited(_process) || _state is LocalAgentProcessState.Starting
                    or LocalAgentProcessState.Reconnecting or LocalAgentProcessState.Stopping ||
                    subject != TryGetUserDeviceKey(_tokenStorageService.GetToken()) ||
                    _appSettingsService.ApiBaseUrl != endpoint.OriginalString) return null;
            }
            return devices.Any(device => string.Equals(device.Id, stored, StringComparison.OrdinalIgnoreCase) &&
                device.RuntimeKind == "local_agent" && !IsRevoked(device) && (!requireOnline || IsOnline(device)))
                ? (endpoint, id) : null;
        }

        private bool ReservedForTray()
            => Guid.TryParse(GetStoredDeviceIdForCurrentUser(), out var id) &&
               Uri.TryCreate(_appSettingsService.ApiBaseUrl, UriKind.Absolute, out var endpoint)
               && Gaia.Sdk.Code.WindowsAgentStatus.IsReserved(endpoint, id);

        public void SyncStateFromDevices(IReadOnlyList<ConnectedDevice> devices)
        {
            if (!IsAvailable)
            {
                SetState(LocalAgentProcessState.Unavailable, MissingRuntimeMessage, LocalAgentProcessReason.HelperMissing, LocalAgentProcessSeverity.Error);
                return;
            }

            bool stopRequested;
            lock (_syncRoot)
            {
                if (_process != null && !HasProcessExited(_process))
                {
                    return;
                }

                stopRequested = _stopRequested;
            }

            if (stopRequested)
            {
                SetState(LocalAgentProcessState.Stopped, StoppedMessage);
                return;
            }

            var onlineDesktopDevice = FindOnlineDesktopDevice(devices, GetStoredDeviceIdForCurrentUser());
            if (onlineDesktopDevice != null)
            {
                lock (_syncRoot)
                {
                    _activeDeviceId = onlineDesktopDevice.Id;
                }

                SetState(LocalAgentProcessState.Running, AlreadyRunningMessage);
                return;
            }

            if (State == LocalAgentProcessState.Running)
            {
                SetState(LocalAgentProcessState.Stopped, "Local Agent is stopped.");
            }
        }

        public async Task<LocalAgentStartResult> StartAsync(LocalAgentStartOptions options, CancellationToken cancellationToken = default)
        {
            if (!IsAvailable)
            {
                SetState(LocalAgentProcessState.Unavailable, MissingRuntimeMessage, LocalAgentProcessReason.HelperMissing, LocalAgentProcessSeverity.Error);
                return new LocalAgentStartResult { Success = false, Message = MissingRuntimeMessage };
            }

            lock (_syncRoot)
            {
                if (_process != null && !HasProcessExited(_process))
                {
                    return new LocalAgentStartResult { Success = true, Message = AlreadyRunningMessage };
                }

                _stopRequested = false;
                _activeDeviceId = null;
                _lastStartOptions = CloneStartOptions(options);
                if (!_isReconnectStart)
                {
                    CancelReconnectLocked();
                    _reconnectAttempt = 0;
                }
            }

            var token = await ResolveAccessTokenAsync();
            if (string.IsNullOrWhiteSpace(token))
            {
                const string message = "Sign in to GAIA Desktop before starting Local Agent.";
                SetState(LocalAgentProcessState.Error, message, LocalAgentProcessReason.AuthMissing, LocalAgentProcessSeverity.Warning);
                return new LocalAgentStartResult { Success = false, Message = message };
            }

            _currentUserDeviceKey = TryGetUserDeviceKey(token);
            if (ReservedForTray())
                return new LocalAgentStartResult { Success = false, Message = "Manage this device from the Local Agent tray." };
            var storedDeviceId = await ResolveStoredDeviceIdAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(storedDeviceId))
            {
                lock (_syncRoot)
                {
                    _activeDeviceId = storedDeviceId;
                }
            }

            var alreadyOnline = await FindOnlineDesktopDeviceAsync(storedDeviceId, cancellationToken);
            if (alreadyOnline != null)
            {
                lock (_syncRoot)
                {
                    _activeDeviceId = alreadyOnline.Id;
                }

                SetState(LocalAgentProcessState.Running, AlreadyRunningMessage);
                return new LocalAgentStartResult { Success = true, Message = AlreadyRunningMessage };
            }

            var access = ResolveAccess(options);
            SetState(LocalAgentProcessState.Starting, "Creating Local Agent session.");

            LocalAgentSession session;
            try
            {
                session = await _connectedDevicesService.CreateLocalAgentSessionAsync($"GAIA Desktop local agent on {Environment.MachineName}", cancellationToken);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to create local-agent session for desktop launch.");
                SetState(LocalAgentProcessState.Error, "Could not create a Local Agent session.", InferReasonFromException(ex), LocalAgentProcessSeverity.Error);
                return new LocalAgentStartResult { Success = false, Message = "Could not create a Local Agent session." };
            }

            try
            {
                var process = CreateProcess(session.SessionId, access, token, options, storedDeviceId);
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                lock (_syncRoot)
                {
                    _process = process;
                }

                SetState(LocalAgentProcessState.Running, "Local Agent is starting.");
                return new LocalAgentStartResult { Success = true, Message = "Local Agent started." };
            }
            catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException or InvalidOperationException)
            {
                _loggerService.Error(ex, "Failed to start local-agent process.");
                SetState(LocalAgentProcessState.Error, "Could not start Local Agent.");
                return new LocalAgentStartResult { Success = false, Message = "Could not start Local Agent." };
            }
        }

        public async Task StopAsync(CancellationToken cancellationToken = default)
        {
            Process? process;
            string? activeDeviceId;

            lock (_syncRoot)
            {
                process = _process;
                activeDeviceId = _activeDeviceId;
                _stopRequested = true;
                CancelReconnectLocked();
                _reconnectAttempt = 0;
            }

            if (process == null || HasProcessExited(process))
            {
                if (ReservedForTray())
                    return;

                await StopDetachedDeviceAsync(activeDeviceId, cancellationToken);
                return;
            }

            SetState(LocalAgentProcessState.Stopping, "Stopping Local Agent.");

            lock (_syncRoot)
            {
                if (ReferenceEquals(_process, process))
                {
                    _process = null;
                }
            }

            try
            {
                if (!HasProcessExited(process))
                {
                    TryKillProcessTree(process);
                    await WaitForExitQuietlyAsync(process, cancellationToken);
                }
            }
            finally
            {
                DisposeProcess(process);
            }

            await DisconnectStoppedDeviceAsync(activeDeviceId, cancellationToken);

            SetState(IsAvailable ? LocalAgentProcessState.Stopped : LocalAgentProcessState.Unavailable, StoppedMessage);
        }

        private async Task DisconnectStoppedDeviceAsync(string? activeDeviceId, CancellationToken cancellationToken)
        {
            var deviceIdToDisconnect = activeDeviceId ?? GetStoredDeviceIdForCurrentUser();
            if (!string.IsNullOrWhiteSpace(deviceIdToDisconnect))
            {
                await DisconnectDeviceQuietlyAsync(deviceIdToDisconnect, cancellationToken);
            }
            else
            {
                var onlineDevice = await FindOnlineDesktopDeviceAsync(null, cancellationToken);
                if (onlineDevice != null)
                {
                    await DisconnectDeviceQuietlyAsync(onlineDevice.Id, cancellationToken);
                }
            }
        }

        private async Task StopDetachedDeviceAsync(string? activeDeviceId, CancellationToken cancellationToken)
        {
            if (!string.IsNullOrWhiteSpace(activeDeviceId))
            {
                await DisconnectDeviceQuietlyAsync(activeDeviceId, cancellationToken);
                SetState(IsAvailable ? LocalAgentProcessState.Stopped : LocalAgentProcessState.Unavailable, StoppedMessage);
                return;
            }

            var storedDeviceId = GetStoredDeviceIdForCurrentUser();
            var onlineDevice = await FindOnlineDesktopDeviceAsync(storedDeviceId, cancellationToken);
            if (onlineDevice != null)
            {
                await DisconnectDeviceQuietlyAsync(onlineDevice.Id, cancellationToken);
                SetState(IsAvailable ? LocalAgentProcessState.Stopped : LocalAgentProcessState.Unavailable, StoppedMessage);
                return;
            }

            SetState(IsAvailable ? LocalAgentProcessState.Stopped : LocalAgentProcessState.Unavailable, "Local Agent is not running.");
        }

        public void Dispose()
        {
            Process? process;
            lock (_syncRoot)
            {
                process = _process;
                _process = null;
                CancelReconnectLocked();
            }

            DisposeProcess(process);
        }

        private Process CreateProcess(string sessionId, string root, string token, LocalAgentStartOptions options, string? deviceId)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = ExpectedExecutablePath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            startInfo.ArgumentList.Add("--session-id");
            startInfo.ArgumentList.Add(sessionId);
            startInfo.ArgumentList.Add("--backend-api-url");
            startInfo.ArgumentList.Add(_appSettingsService.ApiBaseUrl);

            var wsUrl = _appSettingsService.LocalAgentWebSocketUrl;
            startInfo.ArgumentList.Add("--backend-ws-url");
            startInfo.ArgumentList.Add(wsUrl);

            if (string.Equals(options.AccessMode, "Unrestricted", StringComparison.OrdinalIgnoreCase))
            {
                startInfo.ArgumentList.Add("--unrestricted");
            }
            else
            {
                startInfo.ArgumentList.Add("--allow-root");
                startInfo.ArgumentList.Add(root);
                startInfo.ArgumentList.Add("--working-directory");
                startInfo.ArgumentList.Add(root);
            }

            AddDenyFlag(startInfo, options.AllowRead, "--deny-read");
            AddDenyFlag(startInfo, options.AllowWrite, "--deny-write");
            AddDenyFlag(startInfo, options.AllowShell, "--deny-shell");
            AddDenyFlag(startInfo, options.AllowGui, "--deny-gui");

            if (!string.IsNullOrWhiteSpace(deviceId))
            {
                startInfo.ArgumentList.Add("--device-id");
                startInfo.ArgumentList.Add(deviceId);
            }

            startInfo.ArgumentList.Add("--lifecycle-events");
            startInfo.Environment["LOCAL_AGENT_API_ACCESS_TOKEN"] = token;
            startInfo.Environment["NODE_OPTIONS"] = MergeNodeOptions(startInfo.Environment.TryGetValue("NODE_OPTIONS", out var existing) ? existing : null);

            var process = new Process
            {
                StartInfo = startInfo,
                EnableRaisingEvents = true,
            };

            process.OutputDataReceived += Process_OutputDataReceived;
            process.ErrorDataReceived += Process_ErrorDataReceived;
            process.Exited += Process_Exited;

            return process;
        }

        private async Task<string> ResolveAccessTokenAsync()
        {
            var token = _tokenStorageService.GetToken();
            if (!string.IsNullOrWhiteSpace(token) && !_tokenStorageService.IsCloseToExpiry())
            {
                return token;
            }

            return await _authService.RefreshTokenAsync();
        }

        private static string ResolveAccess(LocalAgentStartOptions options)
        {
            if (string.Equals(options.AccessMode, "SelectedFolder", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(options.SelectedRoot)
                && Directory.Exists(options.SelectedRoot))
            {
                return options.SelectedRoot;
            }

            return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        private static string MergeNodeOptions(string? existing)
        {
            if (string.IsNullOrWhiteSpace(existing))
                return "--use-system-ca";

            if (existing.Contains("--use-system-ca", StringComparison.OrdinalIgnoreCase))
                return existing;

            return $"{existing} --use-system-ca";
        }

        private static void AddDenyFlag(ProcessStartInfo startInfo, bool allowed, string flag)
        {
            if (!allowed)
            {
                startInfo.ArgumentList.Add(flag);
            }
        }

        private void Process_OutputDataReceived(object sender, DataReceivedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(e.Data))
            {
                return;
            }

            if (TryHandleLifecycleLine(e.Data))
            {
                return;
            }

            var match = RegisteredDeviceRegex.Match(e.Data);
            if (match.Success)
            {
                var deviceId = match.Groups["deviceId"].Value;
                lock (_syncRoot)
                {
                    _activeDeviceId = deviceId;
                }

                StoreDeviceIdForCurrentUser(deviceId);
                DeviceRegistered?.Invoke(this, new LocalAgentDeviceRegisteredEventArgs(deviceId));
            }
            else
            {
                _loggerService.Debug($"Local Agent: {e.Data}");
            }
        }

        private void Process_ErrorDataReceived(object sender, DataReceivedEventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
            {
                _loggerService.Warn($"Local Agent: {e.Data}");
            }
        }

        private void Process_Exited(object? sender, EventArgs e)
        {
            bool stopRequested;
            Process? processToDispose = null;
            lock (_syncRoot)
            {
                stopRequested = _stopRequested;
                if (sender is Process exitedProcess && ReferenceEquals(_process, exitedProcess))
                {
                    processToDispose = _process;
                    _process = null;
                }
            }

            DisposeProcess(processToDispose);

            if (stopRequested)
            {
                SetState(
                    IsAvailable ? LocalAgentProcessState.Stopped : LocalAgentProcessState.Unavailable,
                    StoppedMessage,
                    LocalAgentProcessReason.Normal,
                    LocalAgentProcessSeverity.Info);
                return;
            }

            if (ShouldReconnectAfterExit())
            {
                StartReconnectLoop();
                return;
            }

            SetState(
                IsAvailable ? LocalAgentProcessState.Error : LocalAgentProcessState.Unavailable,
                "Local Agent exited unexpectedly.",
                LocalAgentProcessReason.ProcessExited,
                LocalAgentProcessSeverity.Error);
        }

        private bool HasProcessExited(Process process)
        {
            try
            {
                return process.HasExited;
            }
            catch (InvalidOperationException ex)
            {
                _loggerService.Warn($"Local-agent process state was unavailable while checking exit status: {ex.Message}");
                return true;
            }
        }

        private void TryKillProcessTree(Process process)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                _loggerService.Warn($"Failed while stopping local-agent process: {ex.Message}");
            }
        }

        private async Task WaitForExitQuietlyAsync(Process process, CancellationToken cancellationToken)
        {
            try
            {
                await process.WaitForExitAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                _loggerService.Warn($"Failed while waiting for local-agent process to exit: {ex.Message}");
            }
        }

        private void DisposeProcess(Process? process)
        {
            if (process == null)
            {
                return;
            }

            process.OutputDataReceived -= Process_OutputDataReceived;
            process.ErrorDataReceived -= Process_ErrorDataReceived;
            process.Exited -= Process_Exited;
            process.Dispose();
        }

        private bool TryHandleLifecycleLine(string line)
        {
            if (!line.StartsWith(LifecycleEventPrefix, StringComparison.Ordinal))
            {
                return false;
            }

            try
            {
                var json = line[LifecycleEventPrefix.Length..];
                using var document = JsonDocument.Parse(json);
                var root = document.RootElement;
                var state = MapLifecycleState(GetString(root, "state"));
                var reason = MapLifecycleReason(GetString(root, "reason"));
                var severity = MapLifecycleSeverity(GetString(root, "severity"));
                var message = BuildFriendlyLifecycleMessage(reason, GetString(root, "message"), state);
                var details = ExtractLifecycleDetails(root);
                var deviceId = GetString(root, "deviceId");

                if (!string.IsNullOrWhiteSpace(deviceId))
                {
                    lock (_syncRoot)
                    {
                        _activeDeviceId = deviceId;
                    }
                }

                SetState(state, message, reason, severity, details);
                return true;
            }
            catch (JsonException ex)
            {
                _loggerService.Warn($"Ignored malformed local-agent lifecycle event: {ex.Message}");
                return true;
            }
        }

        private void LogStateChange(
            LocalAgentProcessState state,
            string? message,
            LocalAgentProcessReason reason,
            LocalAgentProcessSeverity severity,
            IReadOnlyDictionary<string, string>? details)
        {
            var suffix = details is { Count: > 0 }
                ? $" details={JsonSerializer.Serialize(details)}"
                : string.Empty;
            var line = $"Local Agent state changed: state={state}, reason={reason}, message={message ?? ""}{suffix}";
            switch (severity)
            {
                case LocalAgentProcessSeverity.Error:
                    _loggerService.Error(line);
                    break;
                case LocalAgentProcessSeverity.Warning:
                    _loggerService.Warn(line);
                    break;
                default:
                    _loggerService.Info(line);
                    break;
            }
        }

        private static LocalAgentProcessReason InferReasonFromException(Exception exception)
        {
            var message = exception.Message.ToLowerInvariant();
            if (message.Contains("401") || message.Contains("403") || message.Contains("unauthorized"))
            {
                return LocalAgentProcessReason.AuthFailed;
            }

            if (message.Contains("network") || message.Contains("connection") || message.Contains("host") || message.Contains("dns"))
            {
                return LocalAgentProcessReason.BackendUnreachable;
            }

            return LocalAgentProcessReason.Unknown;
        }

        private static LocalAgentProcessState MapLifecycleState(string? state)
        {
            return state switch
            {
                "starting" or "verifying_session" or "connecting" => LocalAgentProcessState.Starting,
                "reconnecting" or "retry_waiting" => LocalAgentProcessState.Reconnecting,
                "connected" or "registered" => LocalAgentProcessState.Running,
                "disconnecting" => LocalAgentProcessState.Stopping,
                "disconnected" or "stopped" => LocalAgentProcessState.Stopped,
                "error" => LocalAgentProcessState.Error,
                _ => LocalAgentProcessState.Error,
            };
        }

        private static LocalAgentProcessReason MapLifecycleReason(string? reason)
        {
            return reason switch
            {
                "auth_failed" => LocalAgentProcessReason.AuthFailed,
                "backend_unreachable" => LocalAgentProcessReason.BackendUnreachable,
                "session_verification_failed" => LocalAgentProcessReason.SessionVerificationFailed,
                "session_expired" => LocalAgentProcessReason.SessionExpired,
                "websocket_error" => LocalAgentProcessReason.WebSocketError,
                "websocket_closed" => LocalAgentProcessReason.WebSocketClosed,
                "device_revoked" => LocalAgentProcessReason.DeviceRevoked,
                "permission_denied" => LocalAgentProcessReason.PermissionDenied,
                "heartbeat_failed" => LocalAgentProcessReason.HeartbeatFailed,
                "malformed_message" => LocalAgentProcessReason.MalformedMessage,
                "action_failed" => LocalAgentProcessReason.ActionFailed,
                "normal" => LocalAgentProcessReason.Normal,
                _ => LocalAgentProcessReason.Unknown,
            };
        }

        private static LocalAgentProcessSeverity MapLifecycleSeverity(string? severity)
        {
            return severity switch
            {
                "error" => LocalAgentProcessSeverity.Error,
                "warn" => LocalAgentProcessSeverity.Warning,
                _ => LocalAgentProcessSeverity.Info,
            };
        }

        private static string BuildFriendlyLifecycleMessage(LocalAgentProcessReason reason, string? fallback, LocalAgentProcessState state)
        {
            return reason switch
            {
                LocalAgentProcessReason.AuthFailed or LocalAgentProcessReason.AuthMissing => "Sign in again to start Local Agent.",
                LocalAgentProcessReason.BackendUnreachable => "Could not reach the GAIA backend. Check your connection and backend URL.",
                LocalAgentProcessReason.HelperMissing => MissingRuntimeMessage,
                LocalAgentProcessReason.SessionExpired => "The Local Agent session expired. Start Local Agent again.",
                LocalAgentProcessReason.SessionVerificationFailed => "Could not verify the Local Agent session. Start Local Agent again.",
                LocalAgentProcessReason.DeviceRevoked => "This device was revoked. Re-authorize Local Agent to connect again.",
                LocalAgentProcessReason.PermissionDenied => "A Local Agent action was blocked by the configured permissions.",
                LocalAgentProcessReason.HeartbeatFailed => "Local Agent heartbeat failed.",
                LocalAgentProcessReason.WebSocketClosed when state == LocalAgentProcessState.Stopped => "Local Agent disconnected.",
                LocalAgentProcessReason.WebSocketError => "Local Agent WebSocket connection failed.",
                LocalAgentProcessReason.MalformedMessage => "Local Agent received an unexpected backend message.",
                LocalAgentProcessReason.ActionFailed => "A Local Agent action failed.",
                _ => string.IsNullOrWhiteSpace(fallback) ? MapDefaultStateMessage(state) : fallback,
            };
        }

        private static string MapDefaultStateMessage(LocalAgentProcessState state)
        {
            return state switch
            {
                LocalAgentProcessState.Unavailable => MissingRuntimeMessage,
                LocalAgentProcessState.Starting => "Starting Local Agent.",
                LocalAgentProcessState.Running => "Local Agent is running.",
                LocalAgentProcessState.Reconnecting => "Reconnecting Local Agent.",
                LocalAgentProcessState.Stopping => "Stopping Local Agent.",
                LocalAgentProcessState.Error => "Local Agent needs attention.",
                _ => "Local Agent is stopped.",
            };
        }

        private static string? GetString(JsonElement element, string propertyName)
        {
            return element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
                ? property.GetString()
                : null;
        }

        private static Dictionary<string, string>? ExtractLifecycleDetails(JsonElement root)
        {
            if (!root.TryGetProperty("details", out var detailsElement) || detailsElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var details = new Dictionary<string, string>();
            foreach (var property in detailsElement.EnumerateObject())
            {
                details[property.Name] = property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString() ?? string.Empty,
                    JsonValueKind.Number => property.Value.ToString(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    _ => string.Empty,
                };
            }

            return details.Count == 0 ? null : details;
        }

        private async Task DisconnectDeviceQuietlyAsync(string deviceId, CancellationToken cancellationToken)
        {
            try
            {
                await _connectedDevicesService.DisconnectDeviceAsync(deviceId, cancellationToken);
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Failed to disconnect local-agent device after process stop: {ex.Message}");
            }
        }

        private void SetState(
            LocalAgentProcessState state,
            string? message,
            LocalAgentProcessReason reason = LocalAgentProcessReason.Normal,
            LocalAgentProcessSeverity severity = LocalAgentProcessSeverity.Info,
            IReadOnlyDictionary<string, string>? details = null)
        {
            lock (_syncRoot)
            {
                if (_state == state && string.Equals(_stateMessage, message, StringComparison.Ordinal))
                {
                    return;
                }

                _state = state;
                _stateMessage = message;
                _lastReason = reason;
            }

            LogStateChange(state, message, reason, severity, details);
            StateChanged?.Invoke(this, new LocalAgentProcessStateChangedEventArgs(state, message, reason, severity, details));
        }

        private bool ShouldReconnectAfterExit()
        {
            lock (_syncRoot)
            {
                return !_stopRequested
                    && _lastStartOptions != null
                    && IsAvailable
                    && !IsPermanentReconnectStopReason(_lastReason);
            }
        }

        private void StartReconnectLoop()
        {
            LocalAgentStartOptions? options;
            CancellationTokenSource cancellationTokenSource;
            lock (_syncRoot)
            {
                options = _lastStartOptions == null ? null : CloneStartOptions(_lastStartOptions);
                if (options == null)
                {
                    return;
                }

                CancelReconnectLocked();
                cancellationTokenSource = new CancellationTokenSource();
                _reconnectCts = cancellationTokenSource;
            }

            _ = Task.Run(() => ReconnectAsync(options, cancellationTokenSource), cancellationTokenSource.Token);
        }

        private async Task<LocalAgentStartResult> RestartAgentAsync(LocalAgentStartOptions options, CancellationTokenSource cancellationTokenSource)
        {
            lock (_syncRoot)
            {
                _isReconnectStart = true;
            }

            try
            {
                return await StartAsync(options, cancellationTokenSource.Token);
            }
            finally
            {
                lock (_syncRoot)
                {
                    _isReconnectStart = false;
                }
            }
        }

        private async Task ReconnectAsync(LocalAgentStartOptions options, CancellationTokenSource cancellationTokenSource)
        {
            while (!cancellationTokenSource.IsCancellationRequested)
            {
                var attempt = Interlocked.Increment(ref _reconnectAttempt);
                var delay = CalculateReconnectDelay(attempt);
                SetState(
                    LocalAgentProcessState.Reconnecting,
                    $"Local Agent reconnecting in {Math.Round(delay.TotalSeconds)}s.",
                    LocalAgentProcessReason.WebSocketClosed,
                    LocalAgentProcessSeverity.Warning,
                    new Dictionary<string, string>
                    {
                        ["attempt"] = attempt.ToString(global::System.Globalization.CultureInfo.InvariantCulture),
                        ["delaySeconds"] = Math.Round(delay.TotalSeconds).ToString(global::System.Globalization.CultureInfo.InvariantCulture),
                    });

                try
                {
                    await Task.Delay(delay, cancellationTokenSource.Token);
                    if (cancellationTokenSource.IsCancellationRequested)
                    {
                        return;
                    }

                    var result = await RestartAgentAsync(options, cancellationTokenSource);

                    if (result.Success)
                    {
                        return;
                    }

                    if (IsPermanentLocalAgentStartFailure(result.Message))
                    {
                        return;
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _loggerService.Error(ex, "Local-agent reconnect attempt failed.");
                }
            }
        }

        private static TimeSpan CalculateReconnectDelay(int attempt)
        {
            var baseDelaySeconds = Math.Min(30, Math.Pow(2, Math.Max(0, attempt - 1)));
            var jitterSeconds = baseDelaySeconds * 0.25;
            var offsetSeconds = (Random.Shared.NextDouble() * jitterSeconds * 2) - jitterSeconds;
            return TimeSpan.FromSeconds(Math.Max(0.25, Math.Min(30, baseDelaySeconds + offsetSeconds)));
        }

        private void CancelReconnectLocked()
        {
            _reconnectCts?.Cancel();
            _reconnectCts?.Dispose();
            _reconnectCts = null;
        }

        private static bool IsPermanentReconnectStopReason(LocalAgentProcessReason reason)
        {
            return reason is LocalAgentProcessReason.AuthFailed
                or LocalAgentProcessReason.AuthMissing
                or LocalAgentProcessReason.DeviceRevoked
                or LocalAgentProcessReason.PermissionDenied
                or LocalAgentProcessReason.SessionExpired
                or LocalAgentProcessReason.SessionVerificationFailed
                or LocalAgentProcessReason.HelperMissing;
        }

        private static bool IsPermanentLocalAgentStartFailure(string message)
        {
            return message.Contains("Sign in", StringComparison.OrdinalIgnoreCase)
                || message.Contains("not available", StringComparison.OrdinalIgnoreCase)
                || message.Contains("runtime was not found", StringComparison.OrdinalIgnoreCase)
                || message.Contains("revoked", StringComparison.OrdinalIgnoreCase);
        }

        private static LocalAgentStartOptions CloneStartOptions(LocalAgentStartOptions options)
        {
            return new LocalAgentStartOptions
            {
                AccessMode = options.AccessMode,
                SelectedRoot = options.SelectedRoot,
                AllowRead = options.AllowRead,
                AllowWrite = options.AllowWrite,
                AllowShell = options.AllowShell,
                AllowGui = options.AllowGui,
            };
        }

        private async Task<string?> ResolveStoredDeviceIdAsync(CancellationToken cancellationToken)
        {
            var storedDeviceId = GetStoredDeviceIdForCurrentUser();
            if (!string.IsNullOrWhiteSpace(storedDeviceId) && await IsUsableDeviceIdAsync(storedDeviceId, cancellationToken))
            {
                return storedDeviceId;
            }

            if (!string.IsNullOrWhiteSpace(storedDeviceId))
            {
                ClearDeviceIdForCurrentUser();
            }

            return null;
        }

        private async Task<bool> IsUsableDeviceIdAsync(string deviceId, CancellationToken cancellationToken)
        {
            try
            {
                var devices = await _connectedDevicesService.ListDevicesAsync(cancellationToken);
                return devices.Any(device =>
                    string.Equals(device.Id, deviceId, StringComparison.OrdinalIgnoreCase)
                    && IsDesktopLocalAgentDevice(device)
                    && !IsRevoked(device));
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Failed to validate stored local-agent device id: {ex.Message}");
                return false;
            }
        }

        private async Task<ConnectedDevice?> FindOnlineDesktopDeviceAsync(string? preferredDeviceId, CancellationToken cancellationToken)
        {
            try
            {
                var devices = await _connectedDevicesService.ListDevicesAsync(cancellationToken);
                return FindOnlineDesktopDevice(devices, preferredDeviceId);
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Failed to inspect connected devices before local-agent start: {ex.Message}");
                return null;
            }
        }

        private static ConnectedDevice? FindOnlineDesktopDevice(IEnumerable<ConnectedDevice> devices, string? preferredDeviceId)
        {
            var desktopDevices = devices
                .Where(device => IsDesktopLocalAgentDevice(device) && IsOnline(device))
                .ToList();

            if (!string.IsNullOrWhiteSpace(preferredDeviceId))
            {
                var preferred = desktopDevices.FirstOrDefault(device => string.Equals(device.Id, preferredDeviceId, StringComparison.OrdinalIgnoreCase));
                if (preferred != null)
                {
                    return preferred;
                }
            }

            return desktopDevices
                .OrderByDescending(device => device.LastSeenAt ?? device.UpdatedAt)
                .FirstOrDefault();
        }

        private static bool IsDesktopLocalAgentDevice(ConnectedDevice device)
        {
            return string.Equals(device.RuntimeKind, "local_agent", StringComparison.OrdinalIgnoreCase)
                && (StartsWithDesktopLabel(device.Label) || StartsWithDesktopLabel(device.DeviceName) || StartsWithDesktopLabel(device.LatestConnection?.Label));
        }

        private static bool StartsWithDesktopLabel(string? value)
        {
            return !string.IsNullOrWhiteSpace(value)
                && value.StartsWith(DesktopLocalAgentLabelPrefix, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsOnline(ConnectedDevice device)
        {
            return string.Equals(device.Status, "online", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsRevoked(ConnectedDevice device)
        {
            return string.Equals(device.Status, "revoked", StringComparison.OrdinalIgnoreCase) || device.RevokedAt.HasValue;
        }

        private string? GetStoredDeviceIdForCurrentUser()
        {
            var userKey = _currentUserDeviceKey ?? TryGetUserDeviceKey(_tokenStorageService.GetToken());
            if (string.IsNullOrWhiteSpace(userKey))
            {
                return null;
            }

            var deviceIds = ReadStoredDeviceIdsByUser();
            return deviceIds.TryGetValue(userKey, out var deviceId) && !string.IsNullOrWhiteSpace(deviceId)
                ? deviceId
                : null;
        }

        private void StoreDeviceIdForCurrentUser(string deviceId)
        {
            var userKey = _currentUserDeviceKey ?? TryGetUserDeviceKey(_tokenStorageService.GetToken());
            if (string.IsNullOrWhiteSpace(userKey))
            {
                _loggerService.Warn("Could not persist local-agent device id because the access token has no user subject.");
                return;
            }

            var deviceIds = ReadStoredDeviceIdsByUser();
            deviceIds[userKey] = deviceId;
            WriteStoredDeviceIdsByUser(deviceIds);
        }

        private void ClearDeviceIdForCurrentUser()
        {
            var userKey = _currentUserDeviceKey ?? TryGetUserDeviceKey(_tokenStorageService.GetToken());
            if (string.IsNullOrWhiteSpace(userKey))
            {
                return;
            }

            var deviceIds = ReadStoredDeviceIdsByUser();
            if (deviceIds.Remove(userKey))
            {
                WriteStoredDeviceIdsByUser(deviceIds);
            }
        }

        private Dictionary<string, string> ReadStoredDeviceIdsByUser()
        {
            var raw = _userSettingsService.Get<string>(UserSettings.LocalAgentDeviceIdsByUser, "{}");
            try
            {
                return JsonSerializer.Deserialize<Dictionary<string, string>>(raw) ?? new Dictionary<string, string>();
            }
            catch (JsonException)
            {
                return new Dictionary<string, string>();
            }
        }

        private void WriteStoredDeviceIdsByUser(Dictionary<string, string> deviceIds)
        {
            _userSettingsService.Set(UserSettings.LocalAgentDeviceIdsByUser, JsonSerializer.Serialize(deviceIds));
        }

        private static string? TryGetUserDeviceKey(string? accessToken)
        {
            if (string.IsNullOrWhiteSpace(accessToken))
            {
                return null;
            }

            var parts = accessToken.Split('.');
            if (parts.Length < 2)
            {
                return null;
            }

            try
            {
                var payload = JsonSerializer.Deserialize<JsonElement>(Encoding.UTF8.GetString(Base64UrlDecode(parts[1])));
                if (payload.TryGetProperty("sub", out var sub) && sub.ValueKind == JsonValueKind.String)
                {
                    var value = sub.GetString();
                    return string.IsNullOrWhiteSpace(value) ? null : $"sub:{value}";
                }
            }
            catch (Exception)
            {
                return null;
            }

            return null;
        }

        private static byte[] Base64UrlDecode(string value)
        {
            var padded = value.Replace('-', '+').Replace('_', '/');
            padded = padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '=');
            return Convert.FromBase64String(padded);
        }
    }
}
