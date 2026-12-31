using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Contracts.Models.ConnectedDevices;
using Gaia.Sdk.Contracts.Models.RealtimeMedia;
using Gaia.Sdk.Contracts.Services.ConnectedDevices;
using GaiaDesktop.Shared.Services.ConnectedDevices;
using System.Collections.ObjectModel;

namespace GaiaDesktop.Shared.ViewModels.ConnectedDevices;

public sealed class RealtimeMediaFleetViewModel : ObservableObject, IDisposable
{
    private const string RefreshFailureMessage = "Could not refresh camera status. No camera action was repeated.";
    private readonly IRealtimeMediaService _media;
    private readonly IConnectedDevicesService _devices;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly CancellationToken _lifetimeToken;
    private bool _refreshing;
    private bool _disposed;
    private bool _polling;
    private long _revision;
    private string _status = string.Empty;
    private string _error = string.Empty;
    private string _analysisPrompt = "Describe important activity in this camera view.";
    private bool _retainEvidence;
    private RealtimeMediaCapabilities _capabilities = new();

    public RealtimeMediaFleetViewModel(IRealtimeMediaService media, IConnectedDevicesService devices)
    {
        _media = media;
        _devices = devices;
        _lifetimeToken = _lifetime.Token;
    }

    public ObservableCollection<RealtimeMediaSourceViewModel> Sources { get; } = new();
    public string Status { get => _status; private set { if (SetProperty(ref _status, value)) OnPropertyChanged(nameof(HasStatus)); } }
    public string Error { get => _error; private set { if (SetProperty(ref _error, value)) OnPropertyChanged(nameof(HasError)); } }
    public bool HasStatus => !string.IsNullOrEmpty(Status);
    public bool HasError => !string.IsNullOrEmpty(Error);
    public string AnalysisPrompt { get => _analysisPrompt; set => SetProperty(ref _analysisPrompt, value); }
    public bool RetainEvidence { get => _retainEvidence; set => SetProperty(ref _retainEvidence, value); }
    public bool HasSources => Sources.Count > 0;
    public bool HasNoSources => Sources.Count == 0;
    public void ReportError(string message) { if (!_disposed) Error = message; }
    public TimeSpan RefreshInterval => TimeSpan.FromSeconds(Sources.Any(row => row.IsSessionActive || row.HasPendingWork) ? 5 : 30);

    public async Task PollAsync()
    {
        if (_polling || _disposed) return;
        _polling = true;
        try
        {
            while (!_disposed)
            {
                await RefreshAsync();
                if (_disposed) return;
                await Task.Delay(RefreshInterval, _lifetimeToken);
            }
        }
        catch (OperationCanceledException) when (_lifetimeToken.IsCancellationRequested)
        {
            // The fleet view has stopped polling.
        }
        finally { _polling = false; }
    }

    public async Task RefreshAsync()
    {
        if (_refreshing || _disposed || Sources.Any(row => row.IsBusy)) return;
        _refreshing = true;
        var revision = _revision;
        try
        {
            var capabilities = await _media.GetCapabilitiesAsync(_lifetimeToken);
            if (_disposed) return;
            var devices = await _devices.ListDevicesAsync(_lifetimeToken);
            if (_disposed) return;
            var sessions = capabilities.Enabled ? await _media.ListSessionsAsync(100, _lifetimeToken) : Array.Empty<RealtimeMediaSession>();
            if (_disposed || revision != _revision) return;
            ApplyCapabilities(capabilities);
            ReconcileSources(devices, sessions);
            await RefreshResultsAsync(capabilities, revision);
        }
        catch (OperationCanceledException) when (_lifetimeToken.IsCancellationRequested)
        {
            // The view is no longer listening for status updates.
        }
        catch { if (!_disposed && string.IsNullOrEmpty(Error)) Error = RefreshFailureMessage; }
        finally { _refreshing = false; }
    }

    private async Task RefreshResultsAsync(RealtimeMediaCapabilities capabilities, long revision)
    {
        foreach (var row in Sources.ToArray())
        {
            if (row.Session == null || !capabilities.Enabled) continue;
            var sessionId = row.Session.Id;
            var recordings = _media.ListRecordingsAsync(sessionId, cancellationToken: _lifetimeToken);
            var analyses = _media.ListAnalysesAsync(sessionId, cancellationToken: _lifetimeToken);
            await Task.WhenAll(recordings, analyses);
            if (_disposed || revision != _revision || row.Session?.Id != sessionId) return;
            row.SetResults(await recordings, await analyses);
        }
        if (Error == RefreshFailureMessage) Error = string.Empty;
    }

    private void ApplyCapabilities(RealtimeMediaCapabilities capabilities)
    {
        _capabilities = capabilities;
        if (!capabilities.Enabled)
            Status = "Realtime media is disabled for this deployment.";
        else if (!capabilities.Ready)
            Status = "Realtime media provider is unavailable. Active streams are reconnecting.";
        else
            Status = string.Empty;
    }

    private void ReconcileSources(IReadOnlyList<ConnectedDevice> devices, IReadOnlyList<RealtimeMediaSession> sessions)
    {
        var keys = new HashSet<string>();
        foreach (var device in devices.Where(device => device.Status != "revoked"))
        {
            foreach (var source in DisplaySources(device))
            {
                var key = $"{device.Id}/{source.SourceId}";
                keys.Add(key);
                var row = Sources.FirstOrDefault(row => row.Key == key);
                if (row == null) { row = new RealtimeMediaSourceViewModel(device.Id, source.SourceId); Sources.Add(row); }
                var session = sessions.Where(session => session.DeviceId == device.Id && session.SourceId == source.SourceId)
                    .OrderByDescending(session => session.UpdatedAt).ThenByDescending(session => session.Revision).FirstOrDefault();
                row.Update(device, source, session, _capabilities);
            }
        }

        foreach (var row in Sources.Where(row => !keys.Contains(row.Key)).ToArray()) Sources.Remove(row);
        OnPropertyChanged(nameof(HasSources));
        OnPropertyChanged(nameof(HasNoSources));
    }

    private static List<RealtimeMediaSourceDescriptor> DisplaySources(ConnectedDevice device)
    {
        if (device.RealtimeMediaSources is { Count: > 0 } sources) return sources;
        return device.Components?.Any(component => component.Role == "realtime_media_publisher") == true
            ? [new() { SourceId = string.Empty, Label = "Camera unavailable" }]
            : [];
    }

    public Task StartAsync(RealtimeMediaSourceViewModel row) => !row.CanStart ? Task.CompletedTask : MutateAsync(row, async token =>
    {
        if (row.SelectedProfile == null || !row.Profiles.Any(profile => profile.Id == row.SelectedProfile.Id)) return;
        row.PendingStart ??= new CreateRealtimeMediaSessionRequest(row.DeviceId, row.SourceId, row.SelectedProfile.Id, Guid.NewGuid().ToString("N"));
        var session = await _media.CreateSessionAsync(row.PendingStart, token);
        if (_disposed) return;
        row.SetSession(session);
        row.PendingStart = null;
    });

    public Task SnapshotAsync(RealtimeMediaSourceViewModel row) => !row.CanAcquire ? Task.CompletedTask : MutateAsync(row, async token =>
    {
        if (row.Session == null) return;
        var snapshot = await _media.CaptureSnapshotAsync(row.Session.Id, token);
        if (!_disposed) row.SnapshotMediaId = snapshot.MediaId;
    });

    public Task RecordAsync(RealtimeMediaSourceViewModel row) => !row.CanRecord ? Task.CompletedTask : MutateAsync(row, async token =>
    {
        if (row.Session == null) return;
        var recording = await _media.StartRecordingAsync(row.Session.Id, token);
        if (!_disposed) row.SetRecording(recording);
    });

    public Task FinishRecordingAsync(RealtimeMediaSourceViewModel row) => MutateAsync(row, async token =>
    {
        if (row.Recording == null) return;
        var recording = await _media.StopRecordingAsync(row.Recording.Id, token);
        if (!_disposed) row.SetRecording(recording);
    });

    public Task AnalyzeAsync(RealtimeMediaSourceViewModel row) => !row.CanAnalyze ? Task.CompletedTask : MutateAsync(row, async token =>
    {
        if (row.Session == null) return;
        if (string.IsNullOrWhiteSpace(AnalysisPrompt) || AnalysisPrompt.Length > 8000)
        { Error = "Analysis needs a prompt of 1 to 8,000 characters."; return; }
        var analysis = await _media.AnalyzeAsync(row.Session.Id, new AnalyzeRealtimeMediaRequest(AnalysisPrompt.Trim(), 3, RetainEvidence), token);
        if (!_disposed) row.SetAnalysis(analysis);
    });

    public Task StopAsync(RealtimeMediaSourceViewModel row) => MutateAsync(row, async token =>
    {
        if (row.Session == null) return;
        var session = await _media.StopSessionAsync(row.Session.Id, token);
        if (!_disposed) { row.SetSession(session); row.PendingStart = null; }
    });

    private async Task MutateAsync(RealtimeMediaSourceViewModel row, Func<CancellationToken, Task> operation)
    {
        if (_disposed || row.IsBusy || !Sources.Contains(row)) return;
        _revision++;
        Error = string.Empty;
        row.IsBusy = true;
        try { await operation(_lifetimeToken); }
        catch (OperationCanceledException) when (_lifetimeToken.IsCancellationRequested)
        {
            // The view closed before the camera operation completed.
        }
        catch { if (!_disposed) Error = "The camera operation could not be confirmed. Refresh status before retrying."; }
        finally
        {
            row.IsBusy = false;
            _revision++;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _revision++;
        // Only cancel this page's requests. The publisher outlives the page.
        try
        {
            _lifetime.Cancel();
        }
        finally
        {
            _lifetime.Dispose();
            Sources.Clear();
        }
    }
}

public sealed class RealtimeMediaSourceViewModel : ObservableObject
{
    private const string RequestedStatus = "requested";
    private const string StartingStatus = "starting";

    private RealtimeMediaProfile? _selectedProfile;
    private bool _busy;
    private bool _supportsWhip;
    private string _snapshotMediaId = string.Empty;
    private RealtimeMediaCapabilities _capabilities = new();
    public RealtimeMediaSourceViewModel(string deviceId, string sourceId) { DeviceId = deviceId; SourceId = sourceId; }
    public string Key => $"{DeviceId}/{SourceId}";
    public string DeviceId { get; }
    public string SourceId { get; }
    public string Title { get; private set; } = string.Empty;
    public string SourceLabel { get; private set; } = string.Empty;
    public string DeviceStatus { get; private set; } = "offline";
    public string Transport { get; private set; } = string.Empty;
    public string SourceSummary => $"{SourceLabel} - {DeviceStatus} - {(Transport == "local_agent_websocket" ? "WebSocket" : Transport.Replace('_', ' '))}";
    public ObservableCollection<RealtimeMediaProfile> Profiles { get; } = new();
    public RealtimeMediaProfile? SelectedProfile { get => _selectedProfile; set { if (SetProperty(ref _selectedProfile, value)) NotifyState(); } }
    public RealtimeMediaSession? Session { get; private set; }
    public RealtimeMediaRecording? Recording { get; private set; }
    public RealtimeMediaAnalysis? Analysis { get; private set; }
    public CreateRealtimeMediaSessionRequest? PendingStart { get; set; }
    public bool IsBusy { get => _busy; set { if (SetProperty(ref _busy, value)) NotifyState(); } }
    public bool IsSessionActive => Session?.State is RequestedStatus or "provisioning" or StartingStatus or "live" or "reconnecting" or "stopping";
    public bool HasPendingWork => Recording?.State is RequestedStatus or StartingStatus or "recording" or "finalizing" || Analysis?.State is "queued" or "sampling" or "running";
    private bool Available => !IsBusy;
    public bool CanStart => Available && !IsSessionActive && string.IsNullOrEmpty(StartBlocker);
    public bool HasStartBlocker => !IsSessionActive && !string.IsNullOrEmpty(StartBlocker);
    public string StartBlocker
    {
        get
        {
            if (!_capabilities.Enabled)
                return "Realtime media is disabled for this deployment.";

            if (DeviceStatus != "online")
                return "Device is offline. Reconnect its runtime, then refresh device status.";

            if (!_capabilities.Ready)
                return "The media service is unavailable. Ask your administrator to check LiveKit configuration and service health.";

            if (string.IsNullOrEmpty(SourceId))
                return "This device has not advertised a live camera source. Check its camera connection and publisher setup, then reconnect the runtime.";

            if (!_supportsWhip)
                return "This source does not support WHIP publishing.";

            if (SelectedProfile == null)
                return "No streaming profile is available. Check the device publisher configuration, then reconnect the runtime.";

            return string.Empty;
        }
    }
    public bool CanChooseProfile => !IsBusy && !IsSessionActive && PendingStart == null;
    public bool CanView => !IsBusy && _capabilities.Ready && Session?.State is "live" or "reconnecting";
    public bool CanAcquire => Available && _capabilities.Enabled && _capabilities.Ready && Session?.State == "live";
    public bool CanRecord => CanAcquire && Recording?.State is not (RequestedStatus or StartingStatus or "recording" or "finalizing");
    public bool CanAnalyze => CanAcquire && _capabilities.VisionEnabled && Analysis?.State is not ("queued" or "sampling" or "running");
    public bool CanFinishRecording => !IsBusy && Recording?.State is RequestedStatus or StartingStatus or "recording";
    public bool CanStop => !IsBusy && IsSessionActive;
    public string StateText
    {
        get
        {
            if (Session == null)
                return "Not streaming";

            if (string.IsNullOrEmpty(Session.FailureCode))
                return Session.State;

            return $"{Session.State} - {Session.FailureCode}";
        }
    }
    public string RecordingText
    {
        get
        {
            if (Recording == null)
                return string.Empty;

            return $"Recording: {Recording.State}{(Recording.Interrupted ? " (interrupted)" : "")}";
        }
    }
    public string AnalysisText => Analysis == null ? string.Empty : $"Analysis: {Analysis.State}";
    public string ExpiryText => Session == null ? string.Empty : $"Session ends {Session.MaximumEndsAt.ToLocalTime():g}";
    public string SnapshotMediaId { get => _snapshotMediaId; set { SetProperty(ref _snapshotMediaId, value); NotifyState(); } }
    public bool HasSnapshot => !string.IsNullOrEmpty(SnapshotMediaId);
    public bool HasRecording => Recording != null;
    public bool HasAnalysis => Analysis != null;
    public bool HasRecordingMedia => Recording?.State == "ready" && !string.IsNullOrEmpty(Recording.MediaId);
    public bool HasAnalysisConversation => !string.IsNullOrEmpty(Analysis?.ConversationId);

    public void Update(ConnectedDevice device, RealtimeMediaSourceDescriptor source, RealtimeMediaSession? session, RealtimeMediaCapabilities capabilities)
    {
        Title = device.Label ?? device.DeviceName ?? device.Id;
        SourceLabel = source.Label ?? source.SourceId;
        _supportsWhip = source.PublisherModes.Contains("whip");
        DeviceStatus = device.Status;
        Transport = device.Transport ?? "local_agent_websocket";
        _capabilities = capabilities;
        var selectedId = SelectedProfile?.Id;
        Profiles.Clear();
        foreach (var profile in source.Profiles) Profiles.Add(profile);
        SelectedProfile = Profiles.FirstOrDefault(profile => profile.Id == (session?.ProfileId ?? selectedId)) ?? Profiles.FirstOrDefault();
        SetSession(session);
    }

    public void SetSession(RealtimeMediaSession? session)
    {
        if (Session?.Id != session?.Id) { Recording = null; Analysis = null; SnapshotMediaId = string.Empty; }
        Session = session;
        if (IsSessionActive) PendingStart = null;
        NotifyState();
    }
    public void SetRecording(RealtimeMediaRecording recording) { Recording = recording; NotifyState(); }
    public void SetAnalysis(RealtimeMediaAnalysis analysis) { Analysis = analysis; NotifyState(); }
    public void SetResults(IReadOnlyList<RealtimeMediaRecording> recordings, IReadOnlyList<RealtimeMediaAnalysis> analyses)
    {
        Recording = recordings.OrderByDescending(item => item.CreatedAt).FirstOrDefault();
        Analysis = analyses.OrderByDescending(item => item.CreatedAt).FirstOrDefault();
        NotifyState();
    }
    private void NotifyState() => OnPropertyChanged(string.Empty);
}
