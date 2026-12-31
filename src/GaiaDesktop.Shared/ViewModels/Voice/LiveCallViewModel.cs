using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Voice;
using GaiaDesktop.Shared.Services.Audio;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using Gaia.Sdk.Contracts.Services.Voice;
using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.Shared.Services.Files;
using System.Collections.ObjectModel;
using System.Net;
using System.Text.Json;
using GaiaDesktop.Shared.Factories.Interfaces;
using GaiaDesktop.Shared.Services.Subagents;

namespace GaiaDesktop.Shared.ViewModels.Voice;
/// <summary>Normalized Live presentation shared by inline and standalone calls.</summary>
public sealed partial class LiveCallViewModel : ObservableObject, IDisposable
{
    private const string AssistantRole = "assistant";
    private const string ConversationIdKey = "conversationId";
    private const string DisconnectedStatus = "Disconnected";
    private const string EpochKey = "epoch";
    private const string RunIdKey = "runId";
    private const string SessionIdKey = "sessionId";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly IDispatcherService dispatcher;
    internal GaiaDesktop.Shared.Models.Integrations.MailScheduleLookup? MailSchedules { get; init; }
    private VoicePresentationQueue presentation;
    private readonly IAudioSessionService audio;
    private readonly VoiceFailureDiagnostics diagnostics;
    private ILiveVoiceSession? failingSession;
    private bool terminalFailure;
    private bool insightOfferAttempted;
    private string? insightConversationId;
    private readonly IVoiceSessionDataService? data;
    private readonly IVoiceCallCoordinator? callCoordinator;
    private readonly IVoiceRoomAudioFactory? roomFactory;
    private readonly ISubagentsService? subagents;
    private readonly IChatMessageViewModelFactory? messageFactory;
    private readonly IWindowsClipboardService? clipboard;
    public bool SupportsSubagents => subagents != null && messageFactory != null && clipboard != null && data != null;

    public Task<bool> SupportsAgentTeamsAsync(CancellationToken token = default) =>
        SupportsSubagents ? subagents!.SupportsAgentTeamsAsync(token) : Task.FromResult(false);
    public IVoiceSessionDataService? TaskData => data;
    private IVoiceRoomAudio? roomAudio;
    private int mediaGeneration;
    private bool providerReady, workerReady, localReady;

    public bool UsesRtc => mediaGeneration > 0;

    public string[] ClientTransports => roomFactory == null ? ["websocket"] : ["webrtc", "websocket"];

    private ILiveVoiceSession? session;
    private CancellationTokenSource? lifetime;
    private Action? recoveryHandler;
    private readonly Dictionary<string, VoiceCaptionViewModel> captions = new();
    private readonly Dictionary<string, VoiceTaskViewModel> tasks = new();
    private readonly Dictionary<string, VoicePendingRequestDto> requests = new();
    private int protocolEpoch, protocolGeneration;
    private int readyRevision;
    private long receivedSequence = -1;
    private long discardedSamples;
    private bool ready;
    private bool enabled;
    private bool microphoneMuted;
    private bool outputMuted;
    private bool recording;
    private bool recordingAllowed;
    private string status = DisconnectedStatus;
    private string error = "";
    private string? connectionError;
    private bool history;

    public bool History
    {
        get => history;

        private set
        {
            SetProperty(ref history, value);
            NotifyCallControls();
        }
    }

    public bool ShowCallControls => !History && Status != DisconnectedStatus;

    public bool ShowSavedAudio => !ShowCallControls;

    public bool ShowRecordingControl => ShowCallControls && (recordingAllowed || recording);

    private void NotifyCallControls()
    {
        OnPropertyChanged(nameof(ShowCallControls));
        OnPropertyChanged(nameof(ShowSavedAudio));
        OnPropertyChanged(nameof(ShowCallEditor));
        OnPropertyChanged(nameof(ShowRecordingControl));
    }

    public bool Enabled
    {
        get => enabled;
        private set => SetProperty(ref enabled, value);
    }

    public bool Ready
    {
        get => ready;

        private set
        {
            if (!value)
            {
                callCoordinator?.CancelInsightOffer();
                StopCamera();
            }

            SetProperty(ref ready, value);
            if (!value)
                ResetCaptionPreview();

            OnPropertyChanged(nameof(ShowCamera));
            OnPropertyChanged(nameof(ShowCallEditor));
            RefreshCommands();
        }
    }

    public string Status
    {
        get => status;

        private set
        {
            SetProperty(ref status, value);
            NotifyCallControls();
        }
    }

    public string Error
    {
        get => error;
        private set => SetProperty(ref error, value);
    }

    public string? SessionId { get; private set; }

    internal bool IsDisplayingSession(ILiveVoiceSession candidate) => ReferenceEquals(session, candidate);

    public int PlaybackInterrupts { get; private set; }
    internal event Action<string>? PlaybackQueued;

    private string? conversationId;

    public event Action<ChatMessageDto, int?, int?>? MessageUpdated;

    public string MicrophoneLabel => microphoneMuted ? "Unmute microphone" : "Mute microphone";
    public bool MicrophoneMuted => microphoneMuted;
    public bool OutputMuted => outputMuted;

    public string OutputLabel => outputMuted ? "Unmute speaker" : "Mute speaker";

    public string RecordingLabel => recording ? "Stop full-call recording" : "Record full call";

    public string RecordingStatus { get; private set; } = "Off";

    public string CaptionText => string.Join("\n", Captions.Select(entry => $"{entry.Speaker}: {entry.Text}"));

    public ObservableCollection<VoiceCaptionViewModel> Captions { get; } = new();

    public ObservableCollection<VoiceTaskViewModel> Tasks { get; } = new();

    public bool HasActivity => Tasks.Count > 0;

    public bool HasTaskHistory => Tasks.Count > 0;

    public string ActivityLabel => $"Activity ({Tasks.Count})" + (Tasks.Any(task => task.NeedsAttention) ? " · Needs attention" : "");

    public ObservableCollection<VoiceRecordingDto> Recordings { get; } = new();

    public IAsyncRelayCommand MicrophoneCommand { get; }

    public IAsyncRelayCommand OutputCommand { get; }

    public IAsyncRelayCommand RecordingCommand { get; }

    public IAsyncRelayCommand<VoiceRecordingDto> ReplayCommand { get; }

    public IAsyncRelayCommand<string> ReplayAllCommand { get; }

    public IAsyncRelayCommand<string> ExportCommand { get; }

    public IRelayCommand StopReplayCommand { get; }

    public IRelayCommand CloseHistoryCommand { get; }

    public VoiceInputViewModel Input { get; }

    private readonly GaiaDesktop.Shared.Services.Runs.RunExperienceService? _experience;
    private GaiaDesktop.Shared.Services.Runs.PlaybackMeasurement? _playbackMeasurement;

    public LiveCallViewModel(
        IDispatcherService dispatcher,
        IAudioSessionService audio,
        IVoiceSessionDataService? data,
        IVoiceCallCoordinator? callCoordinator = null,
        IImageFileService? imageFiles = null,
        IVoiceRoomAudioFactory? roomFactory = null,
        ILoggerService? logger = null,
        IWindowsClipboardService? clipboard = null,
        ISubagentsService? subagents = null,
        IChatMessageViewModelFactory? messageFactory = null,
        ILiveCamera? camera = null,
        GaiaDesktop.Shared.Services.Runs.RunExperienceService? experience = null)
    {
        _experience = experience;
        this.camera = camera;
        this.dispatcher = dispatcher;
        this.audio = audio;
        this.data = data;
        this.subagents = subagents;
        this.messageFactory = messageFactory;
        this.clipboard = clipboard;
        diagnostics = new(logger);
        presentation = new VoicePresentationQueue(dispatcher);
        this.callCoordinator = callCoordinator;
        this.roomFactory = roomFactory;
        Input = new(data, imageFiles, clipboard);
        audio.AudioFailed += OnAudioFailed;
        MicrophoneCommand = new AsyncRelayCommand(() => ControlAsync(ToggleMicrophoneAsync), () => Ready);
        OutputCommand = new AsyncRelayCommand(() => ControlAsync(ToggleOutputAsync), () => Ready);
        RecordingCommand = new AsyncRelayCommand(() => ControlAsync(ToggleRecordingAsync), () => Ready && recordingAllowed);
        ReplayCommand = new AsyncRelayCommand<VoiceRecordingDto>(ReplaySegmentAsync,
            segment => Status == DisconnectedStatus && segment?.MediaId != null && segment.SessionId == SessionId);
        StopReplayCommand = new RelayCommand(() => data?.StopReplay());
        ReplayAllCommand = new AsyncRelayCommand<string>(kind => RecordingCollectionAsync(kind, false), kind => Status == DisconnectedStatus && SessionId != null && kind is "full_call" or AssistantRole);
        ExportCommand = new AsyncRelayCommand<string>(kind => RecordingCollectionAsync(kind, true), kind => SessionId != null && kind is "full_call" or AssistantRole);
        CloseHistoryCommand = new RelayCommand(() => Begin(null));
    }

    private async Task ToggleMicrophoneAsync(ILiveVoiceSession current, CancellationToken token)
    {
        callCoordinator?.CancelInsightOffer();
        microphoneMuted = !microphoneMuted;
        audio.SetMicrophoneMuted(microphoneMuted);
        roomAudio?.SetControls(Ready, microphoneMuted, outputMuted);
        OnPropertyChanged(nameof(MicrophoneLabel));
        await current.SetMicrophoneMutedAsync(microphoneMuted, token);
    }

    private async Task ToggleOutputAsync(ILiveVoiceSession current, CancellationToken token)
    {
        callCoordinator?.CancelInsightOffer();
        outputMuted = !outputMuted;

        if (outputMuted)
        {
            StopPlaybackMeasurement();
            audio.ClearPlayer();
        }

        roomAudio?.SetControls(Ready, microphoneMuted, outputMuted);
        OnPropertyChanged(nameof(OutputLabel));
        await current.SetOutputMutedAsync(outputMuted, token);
    }

    private Task ToggleRecordingAsync(ILiveVoiceSession current, CancellationToken token)
    {
        callCoordinator?.CancelInsightOffer();
        return current.SetRecordingAsync(!recording, token);
    }

    private async Task ReplaySegmentAsync(VoiceRecordingDto? segment)
    {
        if (data == null || segment?.MediaId == null || segment.SessionId != SessionId || !Recordings.Any(item => item.Id == segment.Id && item.MediaId == segment.MediaId))
            return;

        if (callCoordinator?.IsActive == true)
        {
            Error = "End the active voice call before replaying saved audio.";

            return;
        }

        var token = lifetime?.Token ?? CancellationToken.None;

        try
        {
            await data.PlayRecordingAsync(segment.SessionId, segment.Id, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Stopping playback cancels the active segment.
        }
        catch (Exception exception)
        {
            if (!token.IsCancellationRequested)
                Error = exception.Message;
        }
    }

    private async Task RecordingCollectionAsync(string? kind, bool export)
    {
        if (data == null || SessionId == null || kind is not ("full_call" or AssistantRole))
            return;

        if (!export && callCoordinator?.IsActive == true)
        {
            Error = "End the active voice call before replaying saved audio.";

            return;
        }

        var token = lifetime?.Token ?? CancellationToken.None;

        try
        {
            if (export)
                await data.ExportRecordingsAsync(SessionId, kind, token);
            else
                await data.PlayRecordingsAsync(SessionId, kind, token);
        }
        catch (OperationCanceledException)
        {
            // A cancelled playback or export is not a recording error.
        }
        catch (Exception exception)
        {
            if (!token.IsCancellationRequested)
                Error = exception.Message;
        }
    }

    public void Begin(ILiveVoiceSession? current, string? eligibleInsightConversationId = null, VoiceModelDto? selectedModel = null)
    {
        UnsubscribeRecovery();
        roomAudio?.Dispose();
        roomAudio = null;
        mediaGeneration = 0;
        providerReady = false;
        workerReady = false;
        localReady = false;
        lifetime?.Cancel();
        ShowBriefing(null);
        lifetime?.Dispose();
        lifetime = new CancellationTokenSource();
        presentation = new VoicePresentationQueue(dispatcher);
        data?.StopReplay();
        session = current;
        StopPlaybackMeasurement();
        _playbackMeasurement = current != null && _experience != null ? new(_experience) : null;
        textAllowed = true;
        cameraModelId = selectedModel is { IsLive: true, Capabilities.ContinuousVideo: true } ? selectedModel.Id : null;
        catalogStreamFps = selectedModel?.Capabilities?.VideoStreamFps is > 0 and <= 60
            ? selectedModel.Capabilities.VideoStreamFps.Value : 0;
        videoAllowed = false;
        OnPropertyChanged(nameof(AcceptsText));
        protocolEpoch = 0;
        protocolGeneration = 0;
        History = false;
        Enabled = current != null;
        Ready = false;
        Status = current == null ? DisconnectedStatus : "Connecting";
        SessionId = null;
        conversationId = null;
        insightOfferAttempted = false;
        insightConversationId = eligibleInsightConversationId;
        Error = "";
        connectionError = null;
        receivedSequence = -1;
        discardedSamples = 0;
        terminalFailure = false;
        failingSession = null;
        diagnostics.Reset();
        microphoneMuted = false;
        outputMuted = false;
        recording = false;
        recordingAllowed = false;
        captions.Clear();
        Captions.Clear();
        OnPropertyChanged(nameof(CaptionText));
        PlaybackInterrupts = 0;
        ClearTasks();
        Recordings.Clear();
        audio.ConfigureContinuousVoice(current != null);
        RecordingStatus = "Off";
        OnPropertyChanged(nameof(RecordingStatus));
        OnPropertyChanged(nameof(MicrophoneLabel));
        OnPropertyChanged(nameof(OutputLabel));
        OnPropertyChanged(nameof(RecordingLabel));

        if (current != null)
        {
            if (current is IRecoveringLiveVoiceSession recovering)
            {
                var token = lifetime.Token;
                recoveryHandler = () => _ = dispatcher.RunOnUIThreadAsync(() =>
                {
                    if (token.IsCancellationRequested || !IsActiveSession(current))
                        return;

                    PauseAudio("Reconnecting");
                    mediaGeneration = 0;
                });
                recovering.Recovering += recoveryHandler;
            }

            var refreshToken = lifetime.Token;
            _ = Task.Run(() => ReportPlaybackAsync(current, refreshToken), refreshToken);
            _ = Task.Run(() => RefreshDataAsync(refreshToken), refreshToken);
        }
    }

    public async Task OpenHistoryAsync(string savedSessionId, string expectedConversationId)
    {
        if (data == null)
            return;

        if (session != null && Status != DisconnectedStatus)
            throw new InvalidOperationException("End the current call before opening saved audio.");

        Begin(null);

        var token = lifetime!.Token;

        try
        {
            var saved = await data.GetSessionAsync(savedSessionId, token);

            if (token.IsCancellationRequested)
                return;

            if (saved is not { } value || !value.TryGetProperty("session", out var identity) || identity.GetProperty(SessionIdKey).GetString() != savedSessionId || identity.GetProperty(ConversationIdKey).GetString() != expectedConversationId)
                throw new InvalidDataException("Saved voice session does not belong to this conversation.");

            await dispatcher.RunOnUIThreadAsync(() =>
            {
                if (token.IsCancellationRequested)
                    return;

                LoadHistory(savedSessionId, expectedConversationId, identity, value);
            });
            if (await RefreshSavedStateAsync(token) && !token.IsCancellationRequested)
                _ = Task.Run(() => RefreshDataAsync(token), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Closing history cancels the saved state refresh.
        }
        catch (Exception exception)
        {
            await dispatcher.RunOnUIThreadAsync(() =>
            {
                if (token.IsCancellationRequested)
                    return;

                History = true;
                Enabled = true;
                Error = exception.Message;
            });
        }
    }

    private void LoadHistory(string savedSessionId, string expectedConversationId, JsonElement identity, JsonElement value)
    {
        SessionId = savedSessionId;
        conversationId = expectedConversationId;
        History = true;
        Enabled = true;
        Status = DisconnectedStatus;
        CaptureRequestIdentity(identity);
        MergeRequests(VoiceSessionSnapshotDto.ReadPendingRequests(value));

        if (value.TryGetProperty("tasks", out var savedTasks))
            AddSavedTasks(savedTasks.EnumerateArray());
    }

    private void AddSavedTasks(IEnumerable<JsonElement> savedTasks)
    {
        foreach (var task in savedTasks)
        {
            if (task.TryGetProperty(RunIdKey, out var run))
                AddTask(run.GetString());
        }
    }

    public async Task<bool> ApplyAsync(JsonElement value)
    {
        if (!Enabled || !value.TryGetProperty("type", out var typeValue))
            return false;

        var type = typeValue.GetString();
        var payload = value.GetProperty("payload");

        if (type == "voice.caption.preview")
        {
            PreviewCaption(value, payload);

            return true;
        }

        if (ShouldCancelOffer(type, value, payload))
            callCoordinator?.CancelInsightOffer();

        switch (type)
        {
            case "conversation.entry.added":
            case "conversation.entry.updated":
            case "message.persisted":
                QueueTimeline(value);
                break;
            case "voice.session.media":
                await ConnectRoomAsync(value, payload);
                break;
            case "voice.session.media.state":
                await ApplyRoomStateAsync(payload);
                break;
            case "voice.audio.delta":
                await ApplyAudioAsync(payload);
                break;
            case "voice.playback.clear":
                audio.ClearPlayer();
                StopPlaybackMeasurement();
                PlaybackInterrupts++;
                UpdateCaptionPreview(value, AssistantRole, null, "");
                break;
            case "voice.recording.updated":
            case "voice.task.event":
            case "voice.task.associated":
            case "voice.task.result":
            case "voice.request.updated":
                QueueControlEvent(type, value);
                break;
            case "voice.session.ready":
            case "voice.error":
            case "voice.session.closed":
                await ApplySessionEventAsync(type, value);
                break;
        }

        return true; // Live events never enter the legacy Realtime parser.
    }

    private void QueueTimeline(JsonElement value)
    {
        var captured = value.Clone();
        var token = lifetime?.Token ?? CancellationToken.None;
        var current = session;
        presentation.Post(() => ApplyTimeline(captured), exception =>
        {
            if (!token.IsCancellationRequested && ReferenceEquals(current, session))
                OnAudioFailed(exception);
        }, token);
    }

    private async Task ConnectRoomAsync(JsonElement value, JsonElement payload)
    {
        var current = session;
        var token = lifetime?.Token ?? CancellationToken.None;
        var grant = payload.GetProperty("grant").Deserialize<VoiceMediaGrantDto>(Json) ?? throw new InvalidDataException("Missing voice media grant.");

        if (roomFactory == null || current == null)
            throw new NotSupportedException("RTC audio is unavailable.");

        // Install the new room in the same UI turn that checks call ownership.
        var adapter = await DispatchRoomUpdateAsync(() => InstallRoom(current, roomFactory, value, grant, token));

        if (adapter == null || token.IsCancellationRequested || !IsCurrentRoom(current, adapter, grant.MediaGeneration))
            return;

        ObserveRoom(current, adapter, grant.MediaGeneration, token);

        try
        {
            await adapter.ConnectAsync(grant, token);

            if (token.IsCancellationRequested || !IsCurrentRoom(current, adapter, grant.MediaGeneration))
            {
                adapter.Dispose();

                return;
            }

            await current.MediaReadyAsync(grant.MediaGeneration, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            adapter.Dispose();
        }
        catch (Exception exception)
        {
            adapter.Dispose();

            if (!token.IsCancellationRequested && IsCurrentRoom(current, adapter, grant.MediaGeneration))
                await RecoverMediaAsync(current, exception);
        }
    }

    private IVoiceRoomAudio? InstallRoom(ILiveVoiceSession current, IVoiceRoomAudioFactory factory,
        JsonElement value, VoiceMediaGrantDto grant, CancellationToken token)
    {
        if (token.IsCancellationRequested || !IsActiveSession(current))
            return null;

        roomAudio?.Dispose();
        var next = factory.Create();
        roomAudio = next;
        mediaGeneration = grant.MediaGeneration;
        localReady = false;
        workerReady = false;
        audio.SetMicrophoneMuted(true);
        audio.StopRecording();
        audio.ClearPlayer();
        audio.ConfigureContinuousVoice(false);
        SessionId = value.GetProperty(SessionIdKey).GetString();
        conversationId = value.GetProperty(ConversationIdKey).GetString();
        CaptureRequestIdentity(value);
        Ready = false;
        Status = "Connecting audio";

        return next;
    }

    private void ObserveRoom(ILiveVoiceSession current, IVoiceRoomAudio adapter, int generation, CancellationToken token)
    {
        adapter.ConnectionChanged += connected => _ = dispatcher.RunOnUIThreadAsync(() =>
        {
            if (token.IsCancellationRequested || !IsCurrentRoom(current, adapter, generation))
                return;

            localReady = connected;
            UpdateRtcReadiness();
        });
        adapter.Failed += exception =>
        {
            if (!token.IsCancellationRequested && IsCurrentRoom(current, adapter, generation))
                _ = RecoverMediaAsync(current, exception);
        };
    }

    private async Task ApplyRoomStateAsync(JsonElement payload)
    {
        var generation = payload.GetProperty("mediaGeneration").GetInt32();
        if (session is not { } current || roomAudio is not { } adapter || generation != mediaGeneration)
            return;

        var state = payload.GetProperty("state").GetString();
        await dispatcher.RunOnUIThreadAsync(() =>
        {
            if (!IsCurrentRoom(current, adapter, generation))
                return;

            workerReady = state == "connected";
            UpdateRtcReadiness();
        });

        if (state == "disconnected" && IsCurrentRoom(current, adapter, generation))
            await RecoverMediaAsync(current, new IOException("Voice room disconnected."));
    }

    private async Task ApplyAudioAsync(JsonElement payload)
    {
        if (UsesRtc)
            return;

        var sequence = payload.GetProperty("audioSequence").GetInt64();

        if (sequence <= receivedSequence)
            return;

        receivedSequence = sequence;

        var pcm = payload.GetProperty("audio").GetString()!;

        if (outputMuted || !Ready)
            discardedSamples += Convert.FromBase64String(pcm).Length / 2;
        else
        {
            _playbackMeasurement?.FirstChunk(audio);
            await audio.PlayAudioFromBase64(pcm);
            PlaybackQueued?.Invoke(pcm);
        }
    }

    private void QueueControlEvent(string type, JsonElement value)
    {
        var captured = value.Clone();
        var token = lifetime?.Token ?? CancellationToken.None;
        var current = session;
        // Passive UI updates must not hold up the next audio frame.
        presentation.Post(() =>
        {
            if (ReferenceEquals(current, session))
                ApplyControlEvent(type, captured);
        }, exception =>
        {
            if (!token.IsCancellationRequested && ReferenceEquals(current, session))
                OnAudioFailed(exception);
        }, token);
    }

    private async Task ApplySessionEventAsync(string type, JsonElement value)
    {
        // Readiness and termination still settle before subsequent audio is processed.
        var controlLifetime = lifetime;
        await dispatcher.RunOnUIThreadAsync(() =>
        {
            if (!ReferenceEquals(controlLifetime, lifetime) || controlLifetime?.IsCancellationRequested != false)
                return;

            // StopAudio keeps history polling alive. A queued ready event must not restart capture.
            if (type == "voice.session.ready" && Status == DisconnectedStatus)
                return;

            ApplyControlEvent(type, value);
        });
    }

    private void ApplyControlEvent(string? type, JsonElement value)
    {
        var payload = value.GetProperty("payload");

        switch (type)
        {
            case "voice.request.updated":
                if (RequestIdentityMatches(value) && payload.TryGetProperty("request", out var request) && VoicePendingRequestDto.FromJson(request) is { } named)
                    MergeRequests([named]);
                break;
            case "voice.session.ready":
                ApplyReady(value, payload);
                break;
            case "voice.recording.updated":
                ApplyRecording(payload);
                break;
            case "voice.task.event":
            case "voice.task.associated":
                if (payload.TryGetProperty(RunIdKey, out var run))
                    AddTask(run.GetString());
                break;
            case "voice.task.result":
                ApplyTaskResult(payload);
                break;
            case "voice.error":
                ApplyProviderError(payload);
                break;
            case "voice.session.closed":
                StopAudio();
                break;
        }
    }

    private void ApplyReady(JsonElement value, JsonElement payload)
    {
        ResetCaptionPreview();
        ApplyInputCapabilities(payload);
        SessionId = value.GetProperty(SessionIdKey).GetString();
        conversationId = value.TryGetProperty(ConversationIdKey, out var conversation) ? conversation.GetString() : null;
        CaptureRequestIdentity(value);
        Interlocked.Increment(ref readyRevision);
        receivedSequence = -1;
        discardedSamples = 0;
        providerReady = true;
        if (!UsesRtc)
        {
            audio.ConfigureContinuousVoice(true);
            audio.SetMicrophoneMuted(microphoneMuted);
        }

        recording = payload.GetProperty("recording").TryGetProperty("fullCallActive", out var restoredRecording) && restoredRecording.GetBoolean();
        RecordingStatus = recording ? "active" : "Off";
        OnPropertyChanged(nameof(RecordingLabel));
        OnPropertyChanged(nameof(RecordingStatus));
        recordingAllowed = payload.GetProperty("recording").GetProperty("allowed").GetBoolean();
        OnPropertyChanged(nameof(ShowRecordingControl));
        if (UsesRtc)
            UpdateRtcReadiness();
        else
        {
            Ready = true;
            ClearRecoveredConnectionError();
            Status = payload.TryGetProperty("restoredContext", out var restored) && restored.GetBoolean() ? "Ready · restored context" : "Ready";
            StartInsightOffer();
        }
    }

    private void ApplyRecording(JsonElement payload)
    {
        if (payload.TryGetProperty("fullCallActive", out var active))
            recording = Ready && active.GetBoolean();
        if (payload.TryGetProperty("status", out var state))
            RecordingStatus = state.GetString() ?? "Unknown";
        else if (recording)
            RecordingStatus = "Recording";
        else
            RecordingStatus = "Off";
        OnPropertyChanged(nameof(ShowRecordingControl));
        OnPropertyChanged(nameof(RecordingStatus));
        OnPropertyChanged(nameof(RecordingLabel));
    }

    private void ApplyTaskResult(JsonElement payload)
    {
        if (!payload.TryGetProperty(RunIdKey, out var resultRun))
            return;

        AddTask(resultRun.GetString());

        // GAIA emits this canonical result identity before injecting speech. Reserve its
        // timeline position now; recovery fills the content without moving the row.
        if (conversationId != null && SessionId != null && payload.TryGetProperty("resultMessageId", out var resultId) && resultId.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(resultId.GetString()))
            MessageUpdated?.Invoke(new ChatMessageDto { Id = resultId.GetString()!, ConversationId = conversationId, Role = AssistantRole, Voice = new() { SessionId = SessionId, Kind = "task_result", TaskId = payload.TryGetProperty("taskId", out var taskId) ? taskId.GetString() : null } }, null, null);

        if (resultRun.GetString() is { } runId && tasks.TryGetValue(runId, out var resultTask))
            _ = RefreshAnnouncedTaskAsync(resultTask, lifetime?.Token ?? CancellationToken.None);
    }

    private void ApplyProviderError(JsonElement payload)
    {
        if (terminalFailure)
            return;
        Error = payload.TryGetProperty("message", out var message) ? message.GetString() ?? "Voice failed." : "Voice failed.";
        connectionError = Error;
        if (payload.TryGetProperty("fatal", out var fatal) && fatal.GetBoolean())
            StopAudio();
    }

    private void ApplyTimeline(JsonElement value)
    {
        var payload = value.GetProperty("payload");

        if (value.GetProperty("type").GetString() == "message.persisted")
        {
            ApplyTypedMessage(value, payload);

            return;
        }

        var entry = payload.GetProperty("entry");
        ApplyCaption(entry);

        if (SessionId != null && entry.TryGetProperty("voiceClip", out _) && entry.TryGetProperty("id", out var entryId) && entryId.GetString() is { } id)
            callCoordinator?.NotifyClipUpdated(SessionId, id);
    }

    private async Task<T?> DispatchRoomUpdateAsync<T>(Func<T?> update)
    {
        T? result = default;
        await dispatcher.RunOnUIThreadAsync(() => result = update());

        return result;
    }

    private bool IsActiveSession(ILiveVoiceSession current) =>
        ReferenceEquals(current, session) && Status != DisconnectedStatus;

    private bool IsCurrentRoom(ILiveVoiceSession current, IVoiceRoomAudio adapter, int generation) =>
        IsActiveSession(current) && ReferenceEquals(adapter, roomAudio) && generation == mediaGeneration;

    private void UpdateRtcReadiness()
    {
        Ready = providerReady && workerReady && localReady;
        Status = Ready ? "Ready" : "Reconnecting audio";

        if (Ready)
            ClearRecoveredConnectionError();

        roomAudio?.SetControls(Ready, microphoneMuted, outputMuted);
    }

    private void ClearRecoveredConnectionError()
    {
        // Readiness supersedes the old connection notice, but not a newer input or replay error.
        if (!terminalFailure && connectionError != null && Error == connectionError)
            Error = "";

        connectionError = null;
    }

    public void ReportFailure(string message)
    {
        if (!terminalFailure)
        {
            Error = message;
            terminalFailure = true;
        }

        Enabled = true;
        StopAudio();
    }

    public void StopAudio() => PauseAudio(DisconnectedStatus);

    private void StopPlaybackMeasurement()
    {
        Interlocked.Exchange(ref _playbackMeasurement, null)?.Stop();
    }

    private void PauseAudio(string nextStatus)
    {
        StopPlaybackMeasurement();
        Status = nextStatus;
        Ready = false;
        recording = false;
        providerReady = false;
        workerReady = false;
        localReady = false;
        roomAudio?.Dispose();
        roomAudio = null;
        audio.SetMicrophoneMuted(true);
        audio.StopRecording();
        audio.ClearPlayer();
        OnPropertyChanged(nameof(RecordingLabel));
        ReplayCommand.NotifyCanExecuteChanged();
        ReplayAllCommand.NotifyCanExecuteChanged();
        ExportCommand.NotifyCanExecuteChanged();
    }

    public async Task ReportFinalPlaybackAsync(CancellationToken cancellationToken = default)
    {
        if (UsesRtc)
        {
            if (session is { IsOpen: true } rtc && roomAudio?.Playback is { } report)
                await rtc.ReportRtcPlaybackAsync(report, cancellationToken);

            return;
        }

        if (session is { IsOpen: true } current && receivedSequence >= 0)
        {
            var position = audio.GetPlaybackPosition();
            _playbackMeasurement?.Observe(position);
            await current.ReportPlaybackAsync(new(receivedSequence, position.PlayedSamples, position.QueuedSamples, position.DiscardedSamples + discardedSamples), cancellationToken);
        }
    }

    private async Task ReportPlaybackAsync(ILiveVoiceSession current, CancellationToken token)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));

            while (await timer.WaitForNextTickAsync(token))
            {
                if (!ReferenceEquals(session, current))
                    return;

                if (Ready && current.IsOpen)
                    await ReportFinalPlaybackAsync(token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The call ended before the final playback report.
        }
        catch (Exception exception)
        {
            await HandlePlaybackFailureAsync(current, exception, token);
        }
    }

    private async Task HandlePlaybackFailureAsync(ILiveVoiceSession current, Exception exception, CancellationToken token)
    {
        if (token.IsCancellationRequested || !ReferenceEquals(current, session) || !Ready)
            return;

        var reported = false;
        await dispatcher.RunOnUIThreadAsync(() =>
        {
            if (token.IsCancellationRequested || !ReferenceEquals(current, session) || !Ready)
                return;

            diagnostics.Report(VoiceFailureComponent.Playback, exception);
            ReportFailure(exception.Message);
            reported = true;
        });

        if (!reported || token.IsCancellationRequested || !ReferenceEquals(current, session))
            return;

        try
        {
            await current.CloseAsync("playback_failed", token);
        }
        catch (Exception cleanup)
        {
            diagnostics.Report(VoiceFailureComponent.Cleanup, cleanup);
        }
    }

    private async Task RefreshDataAsync(CancellationToken token)
    {
        if (data == null)
            return;

        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
            int? deniedRevision = null;

            while (await timer.WaitForNextTickAsync(token))
            {
                var revision = Volatile.Read(ref readyRevision);
                if (SessionId == null || deniedRevision == revision)
                {
                    if (Status == DisconnectedStatus)
                        return;
                    continue;
                }

                var result = await PollSavedStateAsync(token);
                if (result.Denied)
                    deniedRevision = revision;
                if (!result.Continue)
                    return;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The call no longer needs background updates.
        }
    }

    private async Task<(bool Continue, bool Denied)> PollSavedStateAsync(CancellationToken token)
    {
        try
        {
            return (await RefreshSavedStateAsync(token), false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            await dispatcher.RunOnUIThreadAsync(() =>
            {
                if (!token.IsCancellationRequested && !terminalFailure)
                    Error = exception.Message;
            });

            // The SDK has already attempted token renewal. A background
            // history reader must not keep driving re-authentication.
            // A fresh session.ready after recovery can restart reads.
            var responseStatus = exception switch
            {
                GaiaApiException api => api.StatusCode,
                HttpRequestException http => http.StatusCode,
                _ => null
            };
            var denied = responseStatus is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;
            var stop = Status == DisconnectedStatus && (denied || responseStatus is HttpStatusCode.NotFound or HttpStatusCode.Gone);
            return (!stop, denied);
        }
    }

    // Audio can stop while a task is still running or its recording is being
    // finalized. Require a snapshot requested *after* hangup before settling.
    private async Task<bool> RefreshSavedStateAsync(CancellationToken token)
    {
        if (data == null || SessionId == null)
            return false;

        var disconnected = Status == DisconnectedStatus;
        var currentSessionId = SessionId;
        var recordings = await data.GetRecordingsAsync(currentSessionId, token);
        var saved = await data.GetSessionSnapshotAsync(currentSessionId, token);

        ValidateSavedState(currentSessionId, saved, recordings);

        VoiceTaskViewModel[] currentTasks = [];
        await dispatcher.RunOnUIThreadAsync(() =>
        {
            if (token.IsCancellationRequested || SessionId != currentSessionId)
                return;

            if (saved != null)
                MergeSavedHistory(saved);

            MergeRecordings(recordings);
            currentTasks = Tasks.ToArray();
        });

        await RefreshTasksAsync(currentTasks, currentSessionId, token);

        if (token.IsCancellationRequested || SessionId != currentSessionId)
            return false;

        return NeedsAnotherSnapshot(disconnected, saved, recordings, currentTasks);
    }

    private void ValidateSavedState(string currentSessionId, VoiceSessionSnapshotDto? saved, VoiceRecordingsDto recordings)
    {
        if (saved is { } value && (value.Session.ValueKind != JsonValueKind.Object || value.Session.GetProperty(SessionIdKey).GetString() != currentSessionId || value.Session.GetProperty(ConversationIdKey).GetString() != conversationId))
            throw new InvalidDataException("Saved voice state does not belong to this conversation.");

        if (recordings.Recordings.Any(item => item.SessionId != currentSessionId))
            throw new InvalidDataException("Recording does not belong to this voice session.");
    }

    private void MergeSavedHistory(VoiceSessionSnapshotDto savedHistory)
    {
        if (!History)
        {
            foreach (var entry in savedHistory.Entries)
                ApplyCaption(entry);
        }

        if (RequestSnapshotIsCurrent(savedHistory.Session))
            MergeRequests(savedHistory.PendingRequests);

        AddSavedTasks(savedHistory.Tasks);
    }

    private void MergeRecordings(VoiceRecordingsDto recordings)
    {
        if (!recording && recordings.Status != null)
        {
            RecordingStatus = recordings.Status;
            OnPropertyChanged(nameof(RecordingStatus));
        }

        // Preserve selection while removing recordings deleted since the last read.
        var ids = recordings.Recordings.Select(item => item.Id).ToHashSet();

        foreach (var removed in Recordings.Where(item => !ids.Contains(item.Id)).ToArray())
            Recordings.Remove(removed);

        foreach (var item in recordings.Recordings.OrderBy(item => item.Epoch).ThenBy(item => item.Index))
        {
            var old = Recordings.FirstOrDefault(row => row.Id == item.Id);

            if (old == null)
                Recordings.Add(item);
            else if (old.Status != item.Status || old.MediaId != item.MediaId)
                Recordings[Recordings.IndexOf(old)] = item;
        }
    }

    private async Task RefreshTasksAsync(VoiceTaskViewModel[] currentTasks, string currentSessionId, CancellationToken token)
    {
        foreach (var task in currentTasks)
        {
            try
            {
                if (task.Active)
                    await task.RefreshAsync(token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception exception)
            {
                await dispatcher.RunOnUIThreadAsync(() =>
                {
                    if (!token.IsCancellationRequested && SessionId == currentSessionId) Error = exception.Message;
                });
            }

            if (task.Subagents != null)
                await task.Subagents.RefreshAsync(token);
        }
    }

    private bool NeedsAnotherSnapshot(bool disconnected, VoiceSessionSnapshotDto? saved, VoiceRecordingsDto recordings,
        VoiceTaskViewModel[] currentTasks)
    {
        if (!disconnected || Status != DisconnectedStatus || saved == null ||
            RequestText(saved.Session, "status") is not ("closed" or "failed") ||
            RequestText(saved.Session, "recordingStatus") is "active" or "finalizing" ||
            recordings.Status is "active" or "finalizing" ||
            recordings.Recordings.Any(item => item.Status == "finalizing") ||
            saved.PendingRequests.Any(request => request.State == "accepted_for_dispatch"))
            return true;

        return currentTasks.Any(task => task.Active || task.Subagents?.NeedsRefresh == true);
    }

    private void ApplyTypedMessage(JsonElement value, JsonElement payload)
    {
        if (SessionId == null || conversationId == null ||
            RequestText(value, SessionIdKey) != SessionId || RequestText(value, ConversationIdKey) != conversationId ||
            RequestText(payload, "role") != "user" || RequestText(payload, "provenance") != "typed")
            return;

        var messageId = RequestText(payload, "messageId");

        if (string.IsNullOrWhiteSpace(messageId) || !payload.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
            return;

        var captionId = "typed:" + messageId;

        if (captions.ContainsKey(captionId))
            return;

        var items = ReadTypedContent(content);
        var textContent = string.Join("\n", items.Where(item => item.Type == "text").Select(item => item.Text));
        var imageCount = items.Where(item => item.Type == "image").Select(item => item.MediaId).Distinct().Count();

        if (string.IsNullOrWhiteSpace(textContent) && imageCount == 0)
            return;

        var label = imageCount == 1 ? "1 image attached" : $"{imageCount} images attached";
        var caption = new VoiceCaptionViewModel(captionId, "user");
        var captionText = textContent;
        if (imageCount != 0)
            captionText = string.IsNullOrWhiteSpace(textContent) ? label : textContent + "\n" + label;

        caption.Apply(1, captionText);
        captions.Add(captionId, caption);
        Captions.Add(caption);
        OnPropertyChanged(nameof(CaptionText));
        // Saved typed input is a normal message, not fabricated provider transcript evidence.
        MessageUpdated?.Invoke(new ChatMessageDto { Id = messageId, ConversationId = conversationId, Role = "user", Content = items }, null, null);
    }

    private static List<MessageContentItem> ReadTypedContent(JsonElement content)
    {
        var items = new List<MessageContentItem>();

        foreach (var item in content.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                continue;

            var type = RequestText(item, "type");

            if (type == "text" && RequestText(item, "text") is { Length: > 0 } text)
                items.Add(new() { Type = "text", Text = text });
            else if (type == "image" && RequestText(item, "mediaId") is { Length: > 0 } mediaId)
                items.Add(new() { Type = "image", MediaId = mediaId });
        }

        return items;
    }

    private void ApplyCaption(JsonElement entry)
    {
        var id = entry.GetProperty("id").GetString()!;

        if (!captions.TryGetValue(id, out var caption))
        {
            caption = new VoiceCaptionViewModel(id, entry.GetProperty("speaker").GetString()!);
            captions.Add(id, caption);
            Captions.Add(caption);
        }

        if (!caption.Apply(entry.GetProperty("revision").GetInt32(), entry.GetProperty("text").GetString() ?? "",
            entry.TryGetProperty("partial", out var partial) && partial.ValueKind == JsonValueKind.True))
            return;

        if (conversationId != null && SessionId != null && entry.TryGetProperty("messageId", out var messageId) && !string.IsNullOrWhiteSpace(messageId.GetString()) && (!entry.TryGetProperty(SessionIdKey, out var entrySession) || entrySession.GetString() == SessionId))
            MessageUpdated?.Invoke(new ChatMessageDto { Id = messageId.GetString()!, ConversationId = conversationId, Role = caption.Speaker, Content = [new() { Type = "text", Text = caption.Text }], Voice = new() { SessionId = SessionId, Kind = "spoken" }, Realtime = new() { Source = new() { SessionId = SessionId, EntryId = id } } }, entry.TryGetProperty(EpochKey, out var epoch) ? epoch.GetInt32() : null, entry.TryGetProperty("index", out var index) ? index.GetInt32() : null);

        OnPropertyChanged(nameof(CaptionText));
    }

    private async Task RefreshAnnouncedTaskAsync(VoiceTaskViewModel task, CancellationToken token)
    {
        try
        {
            await task.RefreshAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Ending the call stops refreshing the announced task.
        }
        catch (Exception exception)
        {
            await dispatcher.RunOnUIThreadAsync(() =>
            {
                if (!token.IsCancellationRequested)
                    Error = exception.Message;
            });
        }
    }

    private void AddTask(string? runId)
    {
        if (data == null || string.IsNullOrWhiteSpace(runId) || tasks.ContainsKey(runId))
            return;

        var task = new VoiceTaskViewModel(runId, data, dispatcher, conversationId, Tasks.Count + 1)
        {
            MailSchedules = MailSchedules?.Bind(),
            Subagents = SupportsSubagents && conversationId != null
                ? new(conversationId, runId, subagents!, messageFactory!, dispatcher, clipboard!) : null
        };
        if (task.Subagents != null) task.Subagents.PropertyChanged += SubagentsChanged;
        task.SetDisplayName(requests.Values.FirstOrDefault(request => request.RunId == runId)?.DisplayName);
        task.PropertyChanged += ActivityChanged;
        task.MessageUpdated += TaskMessageUpdated;
        tasks.Add(runId, task);
        Tasks.Add(task);
        NotifyActivity();
    }

    private static string? RequestText(JsonElement value, string key) => value.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null;

    private static int Dimension(JsonElement value, string key) => value.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.Number && field.TryGetInt32(out var number) ? number : 0;

    private void CaptureRequestIdentity(JsonElement value)
    {
        protocolEpoch = Math.Max(protocolEpoch, Dimension(value, EpochKey));
        protocolGeneration = Math.Max(protocolGeneration, Dimension(value, "generation"));
    }

    private bool RequestIdentityMatches(JsonElement value) => SessionId != null && RequestText(value, SessionIdKey) == SessionId && RequestText(value, ConversationIdKey) == conversationId && (protocolEpoch == 0 || Dimension(value, EpochKey) == protocolEpoch) && (protocolGeneration == 0 || Dimension(value, "generation") == protocolGeneration);

    private bool RequestSnapshotIsCurrent(JsonElement identity) => (protocolEpoch == 0 || Dimension(identity, EpochKey) == protocolEpoch) && (protocolGeneration == 0 || Dimension(identity, "generation") == protocolGeneration);

    private void MergeRequests(IEnumerable<VoicePendingRequestDto> incoming)
    {
        foreach (var request in incoming)
            MergeRequest(request);

        foreach (var task in Tasks)
        {
            var request = requests.Values.FirstOrDefault(request => request.RunId == task.RunId);

            if (request != null)
                task.SetDisplayName(request.DisplayName);
        }
    }

    private void MergeRequest(VoicePendingRequestDto request)
    {
        if (string.IsNullOrWhiteSpace(request.Id) || request.Revision < 0)
            return;

        if (!requests.TryGetValue(request.Id, out var previous) || request.Revision > previous.Revision)
        {
            requests[request.Id] = request;
            return;
        }

        if (request.Revision < previous.Revision)
            return;

        // At the same revision, only fill missing fields for a compatible run.
        if (!string.IsNullOrWhiteSpace(previous.RunId) && !string.IsNullOrWhiteSpace(request.RunId) && previous.RunId != request.RunId)
            return;

        requests[request.Id] = new()
        {
            Id = previous.Id,
            Revision = previous.Revision,
            State = previous.State,
            Summary = previous.Summary,
            RunId = string.IsNullOrWhiteSpace(previous.RunId) ? request.RunId : previous.RunId,
            DisplayName = string.IsNullOrWhiteSpace(previous.DisplayName) ? request.DisplayName : previous.DisplayName,
        };
    }

    private void TaskMessageUpdated(ChatMessageDto message)
    {
        if (message.ConversationId == conversationId)
            MessageUpdated?.Invoke(message, null, null);
    }

    private void ActivityChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(VoiceTaskViewModel.NeedsAttention) or nameof(VoiceTaskViewModel.Status))
            NotifyActivity();
    }

    private void SubagentsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(VoiceSubagentActivityViewModel.NeedsAttention)) return;
        foreach (var task in Tasks.Where(task => ReferenceEquals(task.Subagents, sender))) task.NotifySubagentsChanged();
        NotifyActivity();
    }

    private void NotifyActivity()
    {
        OnPropertyChanged(nameof(HasActivity));
        OnPropertyChanged(nameof(HasTaskHistory));
        OnPropertyChanged(nameof(ActivityLabel));
    }

    private void ClearTasks()
    {
        foreach (var task in Tasks)
        {
            if (task.Subagents != null) { task.Subagents.PropertyChanged -= SubagentsChanged; task.Subagents.Dispose(); }
            task.PropertyChanged -= ActivityChanged;
            task.MessageUpdated -= TaskMessageUpdated;
        }

        requests.Clear();
        tasks.Clear();
        Tasks.Clear();
        NotifyActivity();
    }

    private async Task ControlAsync(Func<ILiveVoiceSession, CancellationToken, Task> action)
    {
        if (session == null || !Ready || lifetime == null)
            return;

        var token = lifetime.Token;
        try
        {
            await action(session, token);
        }
        catch (Exception exception)
        {
            if (!token.IsCancellationRequested)
                Error = exception.Message;
        }
    }

    private async Task RecoverMediaAsync(ILiveVoiceSession current, Exception error)
    {
        if (!IsActiveSession(current) || roomAudio is not { } adapter)
            return;

        if (current is not IRecoveringLiveVoiceSession recovering)
        {
            await FailAudioAsync(error);
            return;
        }

        var generation = mediaGeneration;
        var paused = await DispatchRoomUpdateAsync(() =>
        {
            if (!IsCurrentRoom(current, adapter, generation))
                return false;

            PauseAudio("Reconnecting");

            return true;
        });

        if (!paused || !IsActiveSession(current) || roomAudio != null)
            return;

        try
        {
            await recovering.RecoverMediaAsync();
        }
        catch (Exception failure)
        {
            if (IsActiveSession(current) && roomAudio == null)
                await FailAudioAsync(failure);
        }
    }

    private void OnAudioFailed(Exception exception) => _ = FailAudioAsync(exception);

    private async Task FailAudioAsync(Exception exception)
    {
        var current = session;

        if (current == null || lifetime?.IsCancellationRequested == true || Interlocked.CompareExchange(ref failingSession, current, null) != null)
            return;

        diagnostics.Report(VoiceFailureComponent.Capture, exception);

        try
        {
            await dispatcher.RunOnUIThreadAsync(() =>
            {
                if (ReferenceEquals(current, session))
                    ReportFailure(exception.Message);
            });

            if (ReferenceEquals(current, session))
                await current.CloseAsync("audio_device_failed");
        }
        catch (Exception cleanup)
        {
            diagnostics.Report(VoiceFailureComponent.Cleanup, cleanup);
        }
    }

    private void RefreshCommands()
    {
        Input?.Bind(session, SessionId, Ready && AcceptsText);
        MicrophoneCommand?.NotifyCanExecuteChanged();
        OutputCommand?.NotifyCanExecuteChanged();
        RecordingCommand?.NotifyCanExecuteChanged();
        ReplayCommand?.NotifyCanExecuteChanged();
        ReplayAllCommand?.NotifyCanExecuteChanged();
        ExportCommand?.NotifyCanExecuteChanged();
    }

    private void UnsubscribeRecovery()
    {
        if (session is IRecoveringLiveVoiceSession recovering && recoveryHandler != null)
            recovering.Recovering -= recoveryHandler;

        recoveryHandler = null;
    }

    // Only the managed PCM route provides both microphone activity and immediate interruption signals.
    private void StartInsightOffer()
    {
        if (insightOfferAttempted || lifetime == null || SessionId == null || conversationId == null)
            return;

        insightOfferAttempted = true;
        if (!CanHearBriefing)
            return;

        var owner = lifetime;
        callCoordinator?.StartInsightOffer(conversationId, SessionId, audio, request =>
        {
            if (ReferenceEquals(owner, lifetime))
                ShowBriefing(request);
        }, lifetime.Token);
    }

    public void Dispose()
    {
        Input.Dispose();
        ClearTasks();
        UnsubscribeRecovery();
        audio.AudioFailed -= OnAudioFailed;
        lifetime?.Cancel();
        lifetime?.Dispose();
        lifetime = null;
        data?.StopReplay();

        if (Enabled)
            StopAudio();
    }
}

public sealed class VoiceCaptionViewModel(string id, string speaker) : ObservableObject
{
    private string text = "";
    private int revision;

    public string Id { get; } = id;

    public string Speaker { get; } = speaker;

    public string SpeakerLabel => Speaker switch
    {
        "user" => "You",
        "assistant" => "Assistant",
        _ => Speaker
    };

    public string Text
    {
        get => text;
        private set => SetProperty(ref text, value);
    }

    public bool Partial { get; private set; }
    public int Revision => revision;

    public bool Apply(int nextRevision, string nextText, bool partial = false)
    {
        if (nextRevision <= revision)
            return false;

        revision = nextRevision;
        Partial = partial;
        Text = nextText;

        return true;
    }
}
