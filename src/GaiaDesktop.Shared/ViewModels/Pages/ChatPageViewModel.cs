using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using GaiaDesktop.Shared.Services.Runs;
using GaiaDesktop.Shared.ViewModels.Activity;
using GaiaDesktop.Shared.Services.Chat;
using Gaia.Sdk.Contracts.Dto;
using GaiaDesktop.Shared.Dto;
using GaiaDesktop.Shared.Services.Prompts;
using GaiaDesktop.Shared.Services.Speech;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Image;
using GaiaDesktop.Shared.Services.Events;
using Gaia.Sdk.Contracts.Dto.Conversations;
using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Models.Prompts;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Models.Realtime;
using Gaia.Sdk.Contracts.Models.Chat;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.Models.Integrations;
using GaiaDesktop.Shared.Services.Files;
using GaiaDesktop.Shared.Factories.Interfaces;
using GaiaDesktop.Shared.Mappers.Interfaces;
using GaiaDesktop.Shared.Events;
using Gaia.Sdk.Contracts.Resources;
using GaiaDesktop.Shared.Services.Audio;
using GaiaDesktop.Shared.Services.Conversations;
using Gaia.Sdk.Contracts.Models.Conversations;
using Gaia.Sdk.Contracts.Models.Assistants;
using GaiaDesktop.Shared.Models.Dialogs;
using GaiaDesktop.Shared.Models.Notifications;
using GaiaDesktop.Shared.Services.Session;
using Gaia.Sdk.Contracts.Services.Voice;
using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.Shared.Services.Media;
using GaiaDesktop.Shared.Services.Models;
using System.Text.Json;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Collections.Specialized;

namespace GaiaDesktop.Shared.ViewModels.Pages
{
    public sealed partial class ChatPageViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject, IDisposable
    {
        private const string ApproveDecision = "approve";
        private const string DisconnectedStatus = "Disconnected";
        private const string ImageType = "image";
        private const string IntermediateTextType = "intermediate_text";
        private const string ReasoningTextType = "reasoning_text";
        private const string ToolInvocationType = "tool_invocation";

        private static readonly JsonSerializerOptions RealtimeJsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
        };
        private readonly IDispatcherService _dispatcherService;
        private readonly IUserSettingsService _userSettingsService;
        private readonly IDialogService _dialogService;
        private readonly IWindowsClipboardService _windowsService;
        private readonly IChatFileService _chatFileService;
        private readonly IAudioRecorderService _audioService;
        private readonly IMessageReadAloudService _messageReadAloudService;
        private readonly IInAppNotificationService _inAppNotificationService;
        private readonly IEventAggregator _eventAggregator;
        private readonly Gaia.Sdk.Core.IGaiaAuthorizationNotifications? _chatAuthorization;
        private readonly Gaia.Sdk.Core.IGaiaEndpointProvider? _chatEndpoint;
        private readonly IImageFileService _imageFileService;
        private readonly IDefaultPromptResolver _defaultPromptResolver;
        private readonly IChatMessageViewModelFactory _chatMessageViewModelFactory;
        private readonly ISpeechService _speechService;
        private readonly IChatMessageViewModelMapper _chatMessageViewModelMapper;
        private readonly IChatRequestBuilderFactory _chatRequestBuilderFactory;
        private readonly IChatSettingsFactory _chatSettingsFactory;
        private readonly ILoggerService _loggerService;
        private readonly VoiceFailureDiagnostics _voiceDiagnostics;
        private readonly IAppNotificationService _appNotificationService;
        private readonly IRunService _runService;
        private readonly IConversationService _conversationService;
        private readonly IUserSessionService _userSessionService;
        private readonly IRealtimeVoiceSessionService _realtimeVoiceSessionService;
        private readonly IAudioSessionService _realtimeAudioSession;
        private readonly IMediaService _mediaService;
        private readonly IModelManagerService _modelManagerService;
        private readonly ConcurrentDictionary<string, Task<Gaia.Sdk.Contracts.Dto.Media.MediaDto?>> _mediaRefreshes = new();
        private readonly ConditionalWeakTable<MessageContentItem, MediaDeliveryRetryState> _mediaDeliveryRetries = new();
        private bool _isActiveViewModel;
        private bool _isDisposed;
        private string _userInput = string.Empty;
        private bool _isTyping;
        private int _composerOperationActive;
        private bool _isRecording;
        private int newMessageIndex;
        private readonly Dictionary<string, long> _acknowledgedReadSequences = new();
        private readonly Dictionary<string, long> _inflightReadSequences = new();
        private ChatMessageViewModel? _activeRunAssistantMessage;
        private ToolApprovalMessageViewModel? _activeApprovalMessage;
        private IRealtimeVoiceSession? _realtimeVoiceSession;
        private CancellationTokenSource? _realtimeVoiceCts;
        private CancellationTokenSource? _realtimeDurationCts;
        private readonly HashSet<string> _realtimeUserTranscriptItemIds = new();
        private readonly Voice.RealtimePlayback _playback = new();
        private string _realtimeCallStatus = DisconnectedStatus;
        private string _realtimeCallDurationText = "00:00";
        private ObservableCollection<ChatMessageViewModel> _messages = [];
        private ObservableCollection<string> _attachedImages = [];

        private sealed class RealtimeTimelineMetadata
        {
            public string? SessionId { get; init; }

            public string? TurnId { get; init; }

            public string? EntryId { get; init; }

            public string? EntryRole { get; init; }

            public string? EntryStatus { get; init; }

            public int? EntryIndex { get; init; }

            public string? PreviousEntryId { get; init; }

            public string? TimelineItemId { get; init; }

            public string? PreviousItemId { get; init; }

            public string? ContentItemId { get; init; }

            public int? ReceivedSequence { get; init; }

            public bool HasTimeline => !string.IsNullOrWhiteSpace(SessionId) && !string.IsNullOrWhiteSpace(TimelineItemId);

            public bool HasPlacement => !string.IsNullOrWhiteSpace(SessionId) && !string.IsNullOrWhiteSpace(EntryId);
        }

        public event EventHandler? MessageAdded;

        public ICommand SendMessageCommand { get; set; }

        public ICommand DeleteMessagesCommand { get; set; }

        public ICommand StopGeneratingResponseCommand { get; set; }

        public ICommand RecordCommand { get; set; }

        public ICommand AttachVideoCommand { get; }
        public ICommand AttachAudioCommand { get; }
        public ICommand AttachImageCommand { get; set; }

        public ICommand AttachImageFromClipboardCommand { get; set; }

        public ICommand EditChatCommand { get; set; }

        public IAsyncRelayCommand StartRealtimeCallCommand { get; set; }

        public IAsyncRelayCommand EndRealtimeCallCommand { get; set; }

        public IAsyncRelayCommand<MessageContentItem> ApproveRealtimeToolApprovalCommand { get; set; }

        public IAsyncRelayCommand<MessageContentItem> RejectRealtimeToolApprovalCommand { get; set; }

        public RunInspectorViewModel? Inspector { get; }

        public Code.ChatCodeViewModel? Coding { get; }

        public RunRenderTimings? RenderTimings => Inspector?.Timings;

        public bool CanInspectConversation => Inspector is { Valid: true, ConversationAvailable: true } &&
            !string.IsNullOrWhiteSpace(CurrentConversation?.Id);

        public bool IsRenderWindowActive => _appNotificationService.IsWindowActive;

        public ChatPageViewModel(
            IDispatcherService dispatcherService,
            IUserSettingsService userSettingsService,
            IImageFileService imageFileService,
            IDialogService dialogService,
            IWindowsClipboardService windowsService,
            IChatFileService chatFileService,
            IAudioRecorderService audioService,
            IMessageReadAloudService messageReadAloudService,
            IInAppNotificationService inAppNotificationService,
            IEventAggregator eventAggregator,
            IDefaultPromptResolver defaultPromptResolver,
            IChatMessageViewModelFactory chatMessageViewModelFactory,
            ISpeechService SpeechService,
            IChatMessageViewModelMapper chatMessageViewModelMapper,
            IChatRequestBuilderFactory chatRequestBuilderFactory,
            IChatSettingsFactory chatSettingsFactory,
            ILoggerService loggerService,
            IAppNotificationService appNotificationService,
            IRunService runService,
            IConversationService conversationService,
            IUserSessionService userSessionService,
            IRealtimeVoiceSessionService realtimeVoiceSessionService,
            IAudioSessionService realtimeAudioSession,
            IMediaService mediaService,
            IModelManagerService modelManagerService,
            ChatComposerDraftSession? composerDrafts = null,
            IRealtimeProviderService? realtimeProviderService = null,
            IVoiceSessionDataService? voiceSessionData = null,
            IVoiceCallCoordinator? callCoordinator = null,
            IVoiceRoomAudioFactory? roomAudioFactory = null,
            GaiaDesktop.Shared.Services.Subagents.ISubagentsService? subagentsService = null,
            Gaia.Sdk.Images.IImagesClient? paintedImages = null,
            Gaia.Sdk.Core.IGaiaTokenProvider? tokens = null,
            Gaia.Sdk.Core.IGaiaEndpointProvider? endpoint = null,
            ILiveCamera? liveCamera = null,
            GaiaDesktop.Shared.Models.Chat.Interactive.InteractiveSession? interactive = null,
            Gaia.Sdk.Runs.IRunsClient? inspectionClient = null,
            RunExperienceService? experience = null,
            MailScheduleLookup? mailSchedules = null,
            Code.ChatCodeViewModel? coding = null)
        {
            Coding = coding;
            Inspector = inspectionClient != null && experience != null ? new(inspectionClient, experience) : null;
            Interactive = interactive;
            _mailSchedules = mailSchedules?.Bind();
            _dispatcherService = dispatcherService;
            _paintedImages = paintedImages;
            _subagentsService = subagentsService;
            _userSettingsService = userSettingsService;
            _dialogService = dialogService;
            _windowsService = windowsService;
            _chatFileService = chatFileService;
            _audioService = audioService;
            _messageReadAloudService = messageReadAloudService;
            _inAppNotificationService = inAppNotificationService;
            _eventAggregator = eventAggregator;
            _chatAuthorization = tokens as Gaia.Sdk.Core.IGaiaAuthorizationNotifications;
            _chatEndpoint = endpoint;
            _imageFileService = imageFileService;
            _defaultPromptResolver = defaultPromptResolver;
            _chatMessageViewModelFactory = chatMessageViewModelFactory;
            _speechService = SpeechService;
            _chatMessageViewModelMapper = chatMessageViewModelMapper;
            _chatRequestBuilderFactory = chatRequestBuilderFactory;
            _chatSettingsFactory = chatSettingsFactory;
            _loggerService = loggerService;
            _voiceDiagnostics = new(loggerService);
            _appNotificationService = appNotificationService;
            _runService = runService;
            _runService.ActiveRunRegistered += OnActiveRunRegistered;
            _conversationService = conversationService;
            _userSessionService = userSessionService;
            _realtimeVoiceSessionService = realtimeVoiceSessionService;
            _realtimeAudioSession = realtimeAudioSession;
            _mediaService = mediaService;
            _modelManagerService = modelManagerService;
            _composerDrafts = composerDrafts;
            if (_composerDrafts != null) _composerDrafts.ModelOptionsChanged += OnModelOptionsChanged;
            voiceCatalog = realtimeProviderService;
            voiceCallCoordinator = callCoordinator;
            LiveCall = new(dispatcherService, realtimeAudioSession, voiceSessionData, callCoordinator, imageFileService,
                roomAudioFactory, loggerService, windowsService, subagentsService, chatMessageViewModelFactory, liveCamera, experience)
            {
                MailSchedules = mailSchedules
            };
            LiveCall.MessageUpdated += ApplyLiveTimelineMessage;
            CallHistory = new(voiceSessionData, () => CurrentConversation?.Id, OpenCallHistoryAsync);
            LiveCall.PropertyChanged += OnLiveCallChanged;
            _eventAggregator.ChatMessageReceived += OnChatMessageReceived;
            _runService.RunMetadataChanged += OnRunMetadataChanged;
            _eventAggregator.ChatUpdated += OnChatUpdated;
            _eventAggregator.ConversationDeleted += OnConversationDeleted;
            if (_conversationService is IConversationRecallNotifications recall)
                recall.RecallAvailabilityChanged += OnRecallAvailabilityChanged;

            _eventAggregator.LogoutRequested += OnApprovalLogoutRequested;
            _userSettingsService.SettingChanged += OnUserSettingChanged;
            _realtimeAudioSession.AudioChunkCaptured += OnRealtimeAudioChunkCaptured;
            Messages = new ObservableCollection<ChatMessageViewModel>();
            AttachedImages = new ObservableCollection<string>();
            IsTyping = false;
            IsRecording = false;
            DeleteMessagesCommand = new AsyncRelayCommand(DeleteMessages, () => true);
            StopGeneratingResponseCommand = new AsyncRelayCommand(StopGeneratingResponseAsync, CanStopGeneratingResponse);
            SendMessageCommand = new AsyncRelayCommand(SendMessage, () => ComposerAvailable && MediaIssue == null);
            RecordCommand = new AsyncRelayCommand(RecordAudio);
            AttachVideoCommand = new AsyncRelayCommand(() => AttachFilesAsync("video"));
            AttachAudioCommand = new AsyncRelayCommand(() => AttachFilesAsync("audio"));
            AttachImageCommand = new AsyncRelayCommand(() => AttachFilesAsync(ImageType), () => true);
            AttachImageFromClipboardCommand = new AsyncRelayCommand(AttachImageFromClipboard, () => true);
            EditChatCommand = new AsyncRelayCommand(EditChat, () => true);
            StartRealtimeCallCommand = new AsyncRelayCommand(StartRealtimeCallAsync, () => CanStartRealtimeCall);
            EndRealtimeCallCommand = new AsyncRelayCommand(EndRealtimeCallAsync, () => CanEndRealtimeCall);
            ApproveRealtimeToolApprovalCommand = new AsyncRelayCommand<MessageContentItem>(
                contentItem => ProcessInlineRealtimeToolApprovalDecisionAsync(contentItem, ApproveDecision), CanApproveInline);
            RejectRealtimeToolApprovalCommand = new AsyncRelayCommand<MessageContentItem>(contentItem => ProcessInlineRealtimeToolApprovalDecisionAsync(contentItem, "reject"));
        }

        private async Task OpenCallHistoryAsync(string sessionId, string conversationId)
        {
            if (IsRealtimeCallActive || _isDisposed || conversationId != CurrentConversation?.Id)
                return;

            await LiveCall.OpenHistoryAsync(sessionId, conversationId);
            UpdateRealtimeCallBindings();
        }

        private void OnLiveCallChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs change)
        {
            if (change.PropertyName is nameof(LiveCall.Enabled) or nameof(LiveCall.History))
                UpdateRealtimeCallBindings();

            if (change.PropertyName is nameof(LiveCall.AcceptsText))
                OnPropertyChanged(nameof(ShowTextComposer));

            if (change.PropertyName is nameof(LiveCall.Ready) or nameof(LiveCall.Status) && !voiceEnding && LiveCall.Enabled)
                RealtimeCallStatus = LiveCall.Ready ? "Ready" : LiveCall.Status;
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            Coding?.Close();
            Inspector?.Dispose();
            _paintedLifetime.Cancel();
            _paintedLifetime.Dispose();
            StopSubagentRecovery();
            StopRunStatusClock();
            _runMetadata?.Dispose();
            ReleaseDiscussion();
            PreserveComposerDraft();
            if (_composerDrafts != null) _composerDrafts.ModelOptionsChanged -= OnModelOptionsChanged;
            SavedImageReferences.Clear();
            _eventAggregator.ChatMessageReceived -= OnChatMessageReceived;
            _runService.RunMetadataChanged -= OnRunMetadataChanged;
            _userSettingsService.SettingChanged -= OnUserSettingChanged;
            _eventAggregator.ChatUpdated -= OnChatUpdated;
            _eventAggregator.ConversationDeleted -= OnConversationDeleted;
            if (_conversationService is IConversationRecallNotifications recall)
                recall.RecallAvailabilityChanged -= OnRecallAvailabilityChanged;

            _eventAggregator.LogoutRequested -= OnApprovalLogoutRequested;
            _runService.ActiveRunRegistered -= OnActiveRunRegistered;
            _realtimeAudioSession.AudioChunkCaptured -= OnRealtimeAudioChunkCaptured;
            IsActiveViewModel = false;
            if (_userSessionService.ActiveConversationId == CurrentConversation?.Id)
                _userSessionService.SetActiveConversation(null);
            _ = StopGeneratingResponseAsync();
            _ = EndRealtimeCallAsync();
            LiveCall.MessageUpdated -= ApplyLiveTimelineMessage;
            LiveCall.PropertyChanged -= OnLiveCallChanged;
            LiveCall.Dispose();
            CallHistory.Dispose();
            _realtimeAudioSession.Dispose();
            _messageReadAloudService.Stop();
            _messages.CollectionChanged -= Messages_CollectionChanged;
            DetachTimelineMessages();
            GC.SuppressFinalize(this);
        }

        private RunPauseDto? _pausedRun;
        private string _runPauseMessage = "";
        public string RunPauseMessage { get => _runPauseMessage; private set { SetProperty(ref _runPauseMessage, value); OnPropertyChanged(nameof(HasRunPauseNotice)); } }
        public bool HasRunPauseNotice => _pausedRun != null && !string.IsNullOrEmpty(RunPauseMessage);
        private bool HasActiveRun => IsTyping || _pausedRun != null;

        public bool HasCompanionWork => !_isDisposed && !IsRealtimeCallActive && (HasActiveRun || IsCompanionWaiting);

        // A new page can attach to this same response while it is streaming.
        // Keep the fallback clock here until the server supplies run timing.
        public long CompanionWorkStartedAt { get; private set; }

        public bool IsDetachedForCompanion { get; private set; }

        public void SetCompanionDetached(bool detached)
        {
            IsDetachedForCompanion = detached;
            if (detached)
            {
                _messageReadAloudService.Stop();
                CancelDictation();
            }
            else
            {
                if (_pausedRun != null && _conversationRecoveryCts == null)
                    _ = RecoverPendingApprovalForCurrentConversationAsync(_pausedRun);
            }
        }

        // A pending decision retains its owner while polling, submitting or recovering.
        // CanSubmitDecision describes button availability, not the task lifetime.
        public ToolApprovalMessageViewModel? CompanionApproval
        {
            get
            {
                if (_activeApprovalMessage is { } active && active.ConversationId == CurrentConversation.Id
                    && (active.IsPending || active.NeedsRecovery)) return active;

                // Recovery can outlive the active card. Only inspect history if this
                // conversation and run have actually received an approval.
                if (_currentRunId == null || CurrentConversation.Id is not { } id ||
                    !_approvalRevisions.TryGetValue((id, _currentRunId), out var revision)) return null;

                return Messages.OfType<ToolApprovalMessageViewModel>().LastOrDefault(approval =>
                    approval.ConversationId == id && approval.RunId == _currentRunId &&
                    approval.Approval.ApprovalRequestId == revision.RequestId && (approval.IsPending || approval.NeedsRecovery));
            }
        }

        public bool IsCompanionWaiting => CompanionApproval != null;

        public string? CompanionHoldTitle => CompanionApproval?.NeedsRecovery == true
            ? "Check approval status"
            : _pausedRun?.Title ?? CompanionStatus?.PauseTitle;

        public string SendActionLabel
        {
            get
            {
                if (UploadingClip)
                    return "Cancel upload";

                if (HasActiveRun)
                    return "Stop response";

                return "Send message";
            }
        }

        public string RecordActionLabel => IsRecording ? "Stop dictation" : "Dictate message text";

        public string CurrentIcon
        {
            get
            {
                return HasActiveRun ? "\uE71A" : "\uE724";
            }
        }

        public string CurrentRecordIcon
        {
            get
            {
                return IsRecording ? "\uF12E" : "\uE1D6";
            }
        }

        public ICommand CurrentCommand
        {
            get
            {
                return HasActiveRun ? StopGeneratingResponseCommand : SendMessageCommand;
            }
        }

        public string SelectedModel
        {
            get => _userSettingsService.Get<string>(UserSettings.ChatModel) ?? ModelConstants.DefaultChatModel;
            set => _userSettingsService.Set(UserSettings.ChatModel, value);
        }

        public bool IsAssistantChat { get => !string.IsNullOrWhiteSpace(CurrentConversation?.AssistantId); }

        public bool CanDelegateInActivity => CurrentConversation is { Fresh: false, Id.Length: > 0 }
            && !IsRealtimeCallActive && !IsRecording && !HasActiveRun && ComposerAvailable
            && string.IsNullOrWhiteSpace(UserInput) && AttachedImages.Count == 0 && SavedImageReferences.Count == 0;

        public ActivityOrigin? GetDelegationOrigin()
        {
            if (CanDelegateInActivity)
                return new(CurrentConversation.ProjectId, IsAssistantChat ? CurrentConversation.AssistantId : null);

            return null;
        }

        public string IdentityName
        {
            get
            {
                if (IsAssistantChat)
                {
                    if (string.IsNullOrWhiteSpace(CurrentConversation.AssistantName))
                        return "Assistant";

                    return CurrentConversation.AssistantName;
                }

                return "GAIA";
            }
        }

        public string IdentityLabel => $"View {IdentityName}’s identity";

        public bool CurrentModelSupportsVision
        {
            get
            {
                return _modelManagerService.SupportsInput(CurrentConversation?.Model ?? string.Empty, ImageType);
            }
        }

        public bool IsActiveViewModel
        {
            get => _isActiveViewModel;

            set
            {
                if (!value)
                    CancelDictation();

                if (SetProperty(ref _isActiveViewModel, value))
                {
                    if (!value) InvalidateApprovalContext();
                    UpdateRunStatusActivity();
                }
            }
        }

        private ConversationViewModel _currentConversation = new();

        public ConversationViewModel CurrentConversation
        {
            get => _currentConversation;

            set
            {
                if (ReferenceEquals(_currentConversation, value))
                    return;

                CancelDictation();
                StopSubagentRecovery();
                ResetVoiceContext();
                InvalidateApprovalContext();
                _currentRunId = null;
                _pausedRun = null;
                RunPauseMessage = "";
                Inspector?.Close();
                RenderTimings?.Reset();
                _currentConversation = value;
                ResetHistory();
                OnPropertyChanged(nameof(CanInspectConversation));
                OnPropertyChanged(nameof(CanDelegateInActivity));
                OnPropertyChanged(nameof(IdentityName));
                OnPropertyChanged(nameof(IdentityLabel));
                InteractiveRequested = false;
                UpdateRunStatusActivity();
                OnPropertyChanged(nameof(ImageEditingGuidance));
                NotifyPaintedAreaChanged();
            }
        }

        public ObservableCollection<ChatMessageViewModel> Messages
        {
            get => _messages;

            set
            {
                if (ReferenceEquals(_messages, value))
                {
                    return;
                }

                _messages.CollectionChanged -= Messages_CollectionChanged;

                if (SetProperty(ref _messages, value))
                {
                    ConfigureMessageActions(_messages);
                    _messages.CollectionChanged += Messages_CollectionChanged;
                    SynchronizeTimelineMessages();
                    NotifyHistoryVideoChanged();
                }
            }
        }

        public string UserInput
        {
            get => _userInput;
            set
            {
                if (SetProperty(ref _userInput, value))
                    OnPropertyChanged(nameof(CanDelegateInActivity));
            }
        }

        public bool IsTyping
        {
            get => _isTyping;
            set => SetTyping(value, resuming: false);
        }

        private void SetTyping(bool value, bool resuming)
        {
            if (!value && _activeRunAssistantMessage != null)
                _activeRunAssistantMessage.IsStreamingText = false;

            if (value && !_isTyping && !IsCompanionWaiting && (!resuming || CompanionWorkStartedAt == 0))
            {
                CompanionStatus = null;
                _finishUntil = 0;
                CompanionWorkStartedAt = Environment.TickCount64;
            }
            SetProperty(ref _isTyping, value, nameof(IsTyping));
            OnPropertyChanged(nameof(CanDelegateInActivity));
            UpdateCompanionAnchor();
            OnPropertyChanged(nameof(CurrentIcon));
            OnPropertyChanged(nameof(CurrentCommand));
            OnPropertyChanged(nameof(SendActionLabel));
            (StopGeneratingResponseCommand as IRelayCommand)?.NotifyCanExecuteChanged();
            _ = DispatchRealtimeCallBindingsAsync();
        }

        public bool IsStreamingEnabled
        {
            get => _userSettingsService.Get<bool>(UserSettings.StreamReply);
            set => _userSettingsService.Set(UserSettings.StreamReply, value);
        }

        public bool IsSpeechToTextEnabled { get => _userSettingsService.Get<bool>(UserSettings.SpeechToTextEnabled); }

        public bool IsRecording
        {
            get => _isRecording;

            set
            {
                SetProperty(ref _isRecording, value);
                OnPropertyChanged(nameof(CurrentRecordIcon));
                OnPropertyChanged(nameof(RecordActionLabel));
                OnPropertyChanged(nameof(CanDelegateInActivity));
                OnPropertyChanged(nameof(CanStartRealtimeCall));
                StartRealtimeCallCommand?.NotifyCanExecuteChanged();
            }
        }

        public string RealtimeCallStatus
        {
            get => _realtimeCallStatus;

            set
            {
                if (!SetProperty(ref _realtimeCallStatus, value))
                {
                    return;
                }

                OnPropertyChanged(nameof(IsRealtimeCallActive));
                OnPropertyChanged(nameof(ShowTextComposer));
                OnPropertyChanged(nameof(CanDelegateInActivity));
                OnPropertyChanged(nameof(ShowInteractiveRequest));
                NotifyPaintedAreaChanged();
                OnPropertyChanged(nameof(IsRealtimeCallPanelVisible));
                OnPropertyChanged(nameof(CanStartRealtimeCall));
                OnPropertyChanged(nameof(CanEndRealtimeCall));
                OnPropertyChanged(nameof(RealtimeCallStatusSummary));
                StartRealtimeCallCommand?.NotifyCanExecuteChanged();
                EndRealtimeCallCommand?.NotifyCanExecuteChanged();
            }
        }

        public string RealtimeCallDurationText
        {
            get => _realtimeCallDurationText;
            set => SetProperty(ref _realtimeCallDurationText, value);
        }

        public bool IsRealtimeCallActive => RealtimeCallStatus != DisconnectedStatus;

        public bool ShowTextComposer => !IsRealtimeCallActive || SelectedVoiceModel?.IsLive != true
            || (LiveCall.Ready ? LiveCall.AcceptsText : SelectedVoiceModel.Capabilities.TextContext);

        public bool IsRealtimeCallPanelVisible => IsRealtimeCallActive || LiveCall.Enabled;

        private bool ComposerAvailable => Volatile.Read(ref _composerOperationActive) == 0 && _discussion is not { Current: false };

        private void NotifyComposerAvailability()
        {
            OnPropertyChanged(nameof(CanDelegateInActivity));
            OnPropertyChanged(nameof(CanStartRealtimeCall));
            StartRealtimeCallCommand.NotifyCanExecuteChanged();
            (SendMessageCommand as IRelayCommand)?.NotifyCanExecuteChanged();
        }

        // Live can publish Disconnected while its old transport is still being closed.
        public bool CanStartRealtimeCall => !_isDisposed && !voiceEnding && _realtimeVoiceCts == null &&
            _realtimeVoiceSession == null && !HasDiscussionDraft && ComposerAvailable && !IsRealtimeCallActive && !IsTyping && !IsRecording;

        public bool CanEndRealtimeCall => IsRealtimeCallActive;

        public string RealtimeCallProviderLabel => (SelectedVoiceModel?.Provider ?? _userSettingsService.Get<string>(UserSettings.RealtimeProvider) ?? "openai").ToUpperInvariant();

        public string RealtimeCallVoiceLabel => SelectedVoice?.Id ?? _userSettingsService.Get<string>(UserSettings.RealtimeVoice) ?? "marin";

        public string RealtimeCallStatusSummary
        {
            get
            {
                if (IsRealtimeCallActive)
                    return $"{RealtimeCallProviderLabel} · {RealtimeCallVoiceLabel} · {RealtimeCallStatus}";

                if (LiveCall.Enabled)
                    return "Call ended · recordings and task history available";

                return "Start a realtime voice call in this conversation.";
            }
        }

        public ObservableCollection<string> AttachedImages
        {
            get => _attachedImages;
            set
            {
                if (SetProperty(ref _attachedImages, value)) NotifyPaintedAreaChanged();
            }
        }

        public async Task RefreshModelCapabilitiesAsync()
        {
            await _modelManagerService.RefreshDynamicModelsAsync();
            NotifyModelInputChanged();
        }

        private async Task RecordAudio(CancellationToken cancellationToken)
        {
            if (_isDisposed || IsDetachedForCompanion)
                return;

            var conversation = CurrentConversation;
            try
            {
                if (!IsRecording && (!IsSpeechToTextEnabled || IsRealtimeCallActive))
                {
                    return;
                }

                if (!IsRecording)
                {
                    await StartDictationAsync(conversation, cancellationToken);

                    return;
                }

                IsRecording = false;

                await using var stream = await _audioService.StopRecordingAudio();
                cancellationToken.ThrowIfCancellationRequested();
                // A 401 can rotate credentials during recognition. Ignore late results without interrupting that refresh.
                var text = await _speechService.RecognizeSpeechAsync(stream, CancellationToken.None);
                if (cancellationToken.IsCancellationRequested || _isDisposed || !ReferenceEquals(conversation, CurrentConversation))
                    return;

                if (string.IsNullOrWhiteSpace(text))
                {
                    _inAppNotificationService.Display("No speech was recognized.");

                    return;
                }

                UserInput = string.IsNullOrWhiteSpace(UserInput) ? text : $"{UserInput.TrimEnd()} {text}";
            }
            catch (OperationCanceledException)
            {
                // Cancelled dictation leaves the composer unchanged.
            }
            catch (Exception ex)
            {
                if (!_isDisposed && !cancellationToken.IsCancellationRequested)
                    _inAppNotificationService.Display(ex.Message);
            }
        }

        private async Task StartDictationAsync(ConversationViewModel conversation, CancellationToken cancellationToken)
        {
            await _audioService.RecordAudio();
            if (cancellationToken.IsCancellationRequested || _isDisposed || !ReferenceEquals(conversation, CurrentConversation))
            {
                await DiscardDictationAsync();
                return;
            }

            IsRecording = true;
        }

        private void CancelDictation()
        {
            // Starting or transcribing is owned by the command. Between clicks the recorder is active.
            if (RecordCommand is IAsyncRelayCommand command)
                command.Cancel();

            if (IsRecording)
                _ = DiscardDictationAsync();
        }

        private async Task DiscardDictationAsync()
        {
            IsRecording = false;

            try
            {
                await using var unused = await _audioService.StopRecordingAudio();
            }
            catch (Exception)
            {
                // The microphone may have disconnected during navigation.
            }
        }

        private void CopyMessageToPrompt(ChatMessageViewModel? message)
        {
            if (message == null)
            {
                return;
            }

            if (message.Content != null)
            {
                UserInput = ChatContentText.CombineText(message.Content);
            }
        }

        public Task InitializeInstantChat(PromptDto? promptDto = null, bool isolatedDraft = false, string? isolatedDraftId = null)
            => StartInstantChat(promptDto, isolatedDraft ? $"new:media:{isolatedDraftId ?? Guid.NewGuid().ToString("N")}" : "new:default");

        public async Task InitializeDeskMailChatAsync()
        {
            // No account, recipient, provider text or selected review is copied to the composer.
            await StartInstantChat(null, "new:desk:mail", fresh: false);
            if (UserInput.Length == 0 && AttachedImages.Count == 0 && !HasSavedImageReferences)
                UserInput = "Help me with my email. ";
        }

        private Task StartInstantChat(PromptDto? promptDto, string draftKey, bool? fresh = null)
        {
            var instructions = (promptDto != null && !string.IsNullOrEmpty(promptDto.Content)) ? promptDto.Content : null;
            var model = _userSettingsService.Get<string>(UserSettings.ChatModel) ?? ModelConstants.DefaultChatModel;
            CurrentConversation = new ConversationViewModel
            {
                Title = "New Chat",
                Model = model,
                Id = null,
                Fresh = fresh,
                Instructions = instructions ?? string.Empty
            };
            _userSessionService.SetActiveConversation(null);
            RestoreComposerDraft(draftKey);
            OnPropertyChanged(nameof(IsAssistantChat));
            NotifyModelInputChanged();

            return Task.CompletedTask;
        }

        public void InitializeChat(ConversationDto conversation)
        {
            CurrentConversation = ConversationViewModel.FromDto(conversation);
            RestoreComposerDraft(conversation.Id);
            _userSessionService.SetActiveConversation(CurrentConversation.Id);
            OnPropertyChanged(nameof(IsAssistantChat));
            NotifyModelInputChanged();
        }

        public void InitializeChat(Assistant assistant)
        {
            CurrentConversation = new ConversationViewModel
            {
                Title = "New Chat",
                Model = assistant.Model,
                AssistantId = assistant.Id,
                AssistantName = assistant.Name,
                CreatedAt = DateTime.UtcNow,
                Id = null,
            };
            _userSessionService.SetActiveConversation(null);
            RestoreComposerDraft($"new:assistant:{assistant.Id}");
            OnPropertyChanged(nameof(IsAssistantChat));
            NotifyModelInputChanged();
        }

        public async Task LoadMessages(bool recoverInBackground = false, string? aroundMessageId = null)
        {
            var contextVersion = _approvalContextVersion;

            if (string.IsNullOrWhiteSpace(CurrentConversation.Id))
            {
                Messages = [];

                return;
            }

            if (!await LoadHistoryAsync(aroundMessageId))
                return;

            ReconcileLoadedToolInvocations();
            SetActiveRunAssistantMessage(null);
            _activeApprovalMessage = null;
            RestoreApprovalRecoveryContexts();
            UpdateRunStatusActivity();

            if (contextVersion != _approvalContextVersion || _isDisposed)
                return;

            // History is usable before optional activity discovery or a long-lived parent stream completes.
            if (recoverInBackground)
            {
                _ = StartSubagentRecoveryAsync();
                _ = RecoverPendingApprovalForCurrentConversationAsync();
            }
            else
            {
                await StartSubagentRecoveryAsync();
                if (contextVersion == _approvalContextVersion && !_isDisposed) await RecoverPendingApprovalForCurrentConversationAsync();
            }
        }

        private CancellationTokenSource? _conversationRecoveryCts;
        private bool _conversationRecoveryOwnsTyping;
        private bool _conversationRecoveryRunRegistered;

        private async Task RecoverPendingApprovalForCurrentConversationAsync(RunPauseDto? restoring = null)
        {
            var contextVersion = _approvalContextVersion;
            var conversationId = CurrentConversation?.Id;

            if (string.IsNullOrWhiteSpace(conversationId))
            {
                return;
            }

            _conversationRecoveryCts?.Cancel();

            using var recoveryCts = CancellationTokenSource.CreateLinkedTokenSource(_approvalContextCts.Token);
            _conversationRecoveryCts = recoveryCts;
            _conversationRecoveryOwnsTyping = true;
            _conversationRecoveryRunRegistered = restoring != null;
            if (restoring == null) IsTyping = true;

            try
            {
                if (restoring != null)
                {
                    // Re-read only the held run. This does not extend a budget, resume
                    // execution or submit an approval. An external resume reconnects its stream.
                    await _runService.ContinueRunStreamAsync(restoring.RunId, conversationId, recoveryCts.Token);
                    return;
                }

                var recovered = await _runService.RecoverPendingRunForConversationAsync(conversationId, recoveryCts.Token);

                if (recoveryCts.IsCancellationRequested || contextVersion != _approvalContextVersion || _isDisposed)
                    return;

                if (recovered?.PendingApproval == null || string.IsNullOrWhiteSpace(recovered.RunId))
                {
                    return;
                }

                var approvalMessage = CreateToolApprovalMessage(recovered.RunId, recovered.PendingApproval, recovered.LatestSequence);
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    if (!recoveryCts.IsCancellationRequested && contextVersion == _approvalContextVersion && !_isDisposed)
                        AddOrReplaceApprovalMessage(approvalMessage);
                });
            }
            catch (OperationCanceledException) when (recoveryCts.IsCancellationRequested)
            {
                // The active conversation no longer needs the pending approval.
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Failed to recover the run for conversation {conversationId}: {ex.Message}");
            }
            finally
            {
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    FinishConversationRecovery(recoveryCts, contextVersion);
                });
            }
        }

        private void FinishConversationRecovery(CancellationTokenSource recoveryCts, int contextVersion)
        {
            if (!ReferenceEquals(_conversationRecoveryCts, recoveryCts)) return;
            _conversationRecoveryCts = null;
            if (contextVersion == _approvalContextVersion && !_isDisposed && _conversationRecoveryOwnsTyping)
            {
                _conversationRecoveryOwnsTyping = false;
                IsTyping = false;
            }
        }

        private async Task DeleteMessages()
        {
            if (Messages.Count > 0)
            {
                var result = await _dialogService.ShowDeleteDialogAsync(new DeleteConfirmationRequest("Clear displayed messages?", "Clear the messages currently displayed in this chat?", "Clear"));

                if (result)
                {
                    Messages.Clear();
                }
            }
        }

        private bool CanStopGeneratingResponse() => HasActiveRun
            && (!_conversationRecoveryOwnsTyping || _conversationRecoveryRunRegistered);

        private async void OnActiveRunRegistered(object? sender, ActiveRunRegisteredEventArgs registration)
        {
            var contextVersion = _approvalContextVersion;
            var recovery = _conversationRecoveryCts;
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (recovery == null || recovery.IsCancellationRequested || !ReferenceEquals(recovery, _conversationRecoveryCts)
                    || !IsCurrentResponse(contextVersion, registration.ConversationId) || !_conversationRecoveryOwnsTyping)
                    return;
                _currentRunId = registration.RunId;
                _conversationRecoveryRunRegistered = true;
                (StopGeneratingResponseCommand as IRelayCommand)?.NotifyCanExecuteChanged();
            });
        }

        private async Task StopGeneratingResponseAsync()
        {
            if (_clipUpload is { } upload)
            {
                await upload.CancelAsync();
                return;
            }

            if (!CanStopGeneratingResponse())
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(CurrentConversation?.Id))
            {
                try
                {
                    // A user stop supersedes an in-flight snapshot read. Do not
                    // reconnect its stale pre-cancel stream after the cancel response.
                    if (_pausedRun != null) _conversationRecoveryCts?.Cancel();
                    if (!await _runService.CancelActiveRunAsync(CurrentConversation.Id))
                        _inAppNotificationService.Display("No active response is available to stop. Refresh the chat to recover its current status.");
                    else if (_pausedRun?.RunId is { } pausedRunId)
                        await _runService.ContinueRunStreamAsync(pausedRunId, CurrentConversation.Id);
                }
                catch (Exception ex)
                {
                    _loggerService.Error(ex, "Failed to cancel the active Run.");
                    _inAppNotificationService.Display("The active response could not be cancelled.");
                }
            }
        }

        private void OnUserSettingChanged(object? sender, string e)
        {
            if (e == UserSettings.ShowRunStatusAndDuration) UpdateRunStatusActivity();
            if (e.StartsWith("Interactive.", StringComparison.Ordinal))
            {
                InteractiveRequested = false;
                available = false;
                OnPropertyChanged(nameof(ShowInteractiveRequest));
                _ = DiscoverInteractiveAsync();
            }
            OnPropertyChanged(nameof(ImageEditingGuidance));
            NotifyPaintedAreaChanged();
            OnPropertyChanged(nameof(ShowToolInvocations));

            if (e == UserSettings.StreamReply)
            {
                OnPropertyChanged(nameof(IsStreamingEnabled));
            }

            if (e == UserSettings.RealtimeProvider || e == UserSettings.RealtimeVoice)
            {
                _ = DispatchRealtimeCallBindingsAsync();
            }
        }

        private async void OnChatMessageReceived(object? sender, MessageReceivedEvent message)
        {
            var contextVersion = _approvalContextVersion;
            if (message.Message is not ChatResponseDto chatResponseDto || message.ChatId == null ||
                !IsCurrentResponse(contextVersion, message.ChatId))
                return;

            if (chatResponseDto.SubagentActivityChanged)
            {
                await RefreshSubagentsSafelyAsync();
                return;
            }

            var content = chatResponseDto.Content.ToList();
            if (content.Any(item => !string.IsNullOrWhiteSpace(item.MediaId)) &&
                chatResponseDto.SettledRunStatus == null && chatResponseDto.Pause == null &&
                chatResponseDto.Failure == null && chatResponseDto.PendingApproval == null)
            {
                if (_currentRunId != null && !string.IsNullOrEmpty(chatResponseDto.RunId) && chatResponseDto.RunId != _currentRunId)
                    return;
                await RefreshExpiredMediaUrlsAsync(content);
            }

            // Run events may arrive on a worker. Accepting a run sets the bound
            // SourceRunId, so accept and apply each update in the same UI queue slot.
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (!IsCurrentResponse(contextVersion, message.ChatId) || !AcceptRunResponse(chatResponseDto))
                    return;

                ApplyChatResponse(chatResponseDto, content);
            });
        }

        private void ApplyChatResponse(ChatResponseDto chatResponseDto, List<MessageContentItem> content)
        {
            if (chatResponseDto.SettledRunStatus is { } settledStatus)
            {
                SettleChatResponse(chatResponseDto, settledStatus);
                return;
            }

            if (chatResponseDto.Pause != null)
            {
                PresentRunPause(chatResponseDto.Pause);
                return;
            }

            if (chatResponseDto.RunId is { } resumedId && _pausedRun?.RunId == resumedId)
            {
                _pausedRun = null;
                RunPauseMessage = "";
                SetTyping(true, resuming: true);
            }

            if (chatResponseDto.Failure != null)
            {
                PresentRunFailure(chatResponseDto.Failure);
                return;
            }

            if (chatResponseDto.PendingApproval != null && !string.IsNullOrWhiteSpace(chatResponseDto.RunId))
            {
                var approvalMessage = CreateToolApprovalMessage(chatResponseDto.RunId, chatResponseDto.PendingApproval, chatResponseDto.LatestSequence);
                AddOrReplaceApprovalMessage(approvalMessage);
                return;
            }

            if (chatResponseDto.IsIntermediateMessageComplete)
            {
                ApplyCompletedResponse(chatResponseDto, content);
                return;
            }

            ApplyResponseDeltas(content);
        }

        private void SettleChatResponse(ChatResponseDto chatResponseDto, string settledStatus)
        {
            _pausedRun = null;
            RunPauseMessage = "";
            if (_currentRunId == chatResponseDto.RunId) _currentRunId = null;
            if (settledStatus == "completed" && chatResponseDto.RunId is { Length: > 0 } completedRun)
                _ = AttachSavedAnswersAsync(Messages.Where(row => row.SourceRunId == completedRun));

            if (_activeRunAssistantMessage != null)
            {
                _activeRunAssistantMessage.IsAwaitingResponse = false;
                _activeRunAssistantMessage.IsStreamingText = false;
                _activeRunAssistantMessage.IsIncomplete = settledStatus != "completed";
            }
            IsTyping = false;
        }

        private void ApplyCompletedResponse(ChatResponseDto chatResponseDto, List<MessageContentItem> content)
        {
            if (chatResponseDto.ReplaceContent)
            {
                ReplaceAssistantContent(content, chatResponseDto.RunId, chatResponseDto.LatestSequence);
                if (_activeRunAssistantMessage is { } answer)
                    answer.ApplyPersistedMetadata(chatResponseDto, CanShowSources, VisibleSources);
                ObserveSummary();

                return;
            }

            foreach (var contentItem in content)
            {
                ApplyResponseItem(contentItem, chatResponseDto);
            }

            if (_activeRunAssistantMessage is { } recovered && recovered.SourceRunId == chatResponseDto.RunId)
            {
                recovered.ApplyPersistedMetadata(chatResponseDto, CanShowSources, VisibleSources);
                ObserveSummary();
            }
        }

        private void ApplyResponseItem(MessageContentItem contentItem, ChatResponseDto chatResponseDto)
        {
            if (contentItem.Type == ReasoningTextType && !string.IsNullOrEmpty(contentItem.Text))
            {
                CompleteAssistantReasoningItem(contentItem.Text, contentItem.ContentItemId);
                return;
            }

            if (contentItem.Type == IntermediateTextType && !string.IsNullOrEmpty(contentItem.Text))
            {
                SetAssistantContentText(IntermediateTextType, contentItem.Text, contentItem.ContentItemId);
                return;
            }

            if (contentItem.Type == "text" && !string.IsNullOrEmpty(contentItem.Text))
            {
                SetAssistantContentText("text", contentItem.Text, contentItem.ContentItemId);
                return;
            }

            if (contentItem.Type == ToolInvocationType)
            {
                UpsertAssistantContentItem(contentItem, runId: chatResponseDto.RunId, sequence: chatResponseDto.LatestSequence);
                return;
            }

            if (contentItem.Type is ImageType or "audio" or "video" or "document" or "file")
            {
                UpsertAssistantContentItem(contentItem);
            }
        }

        private void ApplyResponseDeltas(List<MessageContentItem> content)
        {
            foreach (var contentItem in content)
            {
                if (string.IsNullOrEmpty(contentItem.Text)) continue;
                if (contentItem.Type == "text")
                {
                    ApplyAssistantContentDelta("text", contentItem.Text ?? string.Empty, contentItem.ContentItemId);
                }
                else if (contentItem.Type == IntermediateTextType)
                {
                    ApplyAssistantContentDelta(IntermediateTextType, contentItem.Text ?? string.Empty, contentItem.ContentItemId, replace: !string.IsNullOrEmpty(contentItem.ContentItemId));
                }
                else if (contentItem.Type == ReasoningTextType)
                {
                    ApplyAssistantContentDelta(ReasoningTextType, contentItem.Text ?? string.Empty, contentItem.ContentItemId);
                }
            }
        }

        private void ChatViewModel_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            MessageAdded?.Invoke(this, EventArgs.Empty);
        }

        public async Task SendMessage()
        {
            if (_isDisposed || IsRecording || Interlocked.CompareExchange(ref _composerOperationActive, 1, 0) != 0)
                return;

            try
            {
                NotifyComposerAvailability();
                await SendMessageCoreAsync();
            }
            finally
            {
                Interlocked.Exchange(ref _composerOperationActive, 0);
                RenderTimings?.DiscardUnboundSend();
                NotifyComposerAvailability();
            }
        }

        private async Task SendMessageCoreAsync()
        {
            if (!ReadyToReply())
                return;

            if (MediaIssue is { } issue)
            {
                _inAppNotificationService.Display(issue);
                return;
            }

            if (_realtimeVoiceSession is ILiveVoiceSession live)
            {
                await SendLiveInputAsync(live);

                return;
            }

            if (!CanSubmitDraft()) return;

            _userSessionService.ReportInteraction();

            RenderTimings?.Send();

            // Creating a conversation, writing its title or preparing media may yield
            // while preferences load or change. A later opt-in applies to the next send.
            var consent = _expressiveConsent;
            var interactive = UseInteractive;
            var codeTools = Coding?.ToolsFor(CurrentConversation) ?? [];
            var draft = new OutgoingDraft(UserInput, AttachedImages.ToList(), SavedImageReferences.ToList());
            var options = new SendOptions(VideoOptions, AudioOptions, FastModeEnabled, interactive, codeTools);
            var painted = PaintedArea;
            if (painted != null)
            {
                var selection = await PrepareDraftSelectionAsync(draft, painted);
                if (selection == null) return;

                draft = draft with { Selection = selection };
            }

            // A text send is independent of the voice call lifetime.
            if (!await PrepareConversationAsync(draft.Message, CancellationToken.None) || !ReadyToReply() || !ValidateSendOptions(options))
                return;

            var retainUntilAccepted = RetainUntilAccepted(draft);
            if (retainUntilAccepted && (MediaIssue != null || !MatchesDraft(draft))) return;

            var sendingConversation = CurrentConversation;
            var submittedDraftKey = sendingConversation?.Id ?? _composerDraftKey;
            void ClearDraft() => ClearSubmittedDraft(draft, painted, retainUntilAccepted, sendingConversation, submittedDraftKey);

            if (!retainUntilAccepted) ClearDraft();
            CompanionDialogueEligible = consent != null && ReferenceEquals(consent, _expressiveConsent)
                && !string.IsNullOrWhiteSpace(draft.Message);
            await SendChatRequest(draft, options, !retainUntilAccepted ? null : () => _dispatcherService.RunOnUIThreadAsync(ClearDraft));
        }

        private async Task SendLiveInputAsync(ILiveVoiceSession live)
        {
            if (!LiveCall.AcceptsText)
            {
                _inAppNotificationService.Display("Speak during this call. Your draft will be available when the call ends.");
                return;
            }

            if (HasPaintedArea)
            {
                _inAppNotificationService.Display("End the voice call or clear the painted selection before sending.");
                return;
            }
            var draft = UserInput;
            var submittedConversation = CurrentConversation?.Id;
            var paths = AttachedImages.ToArray();
            var saved = SavedImageReferences.ToArray();

            try
            {
                await LiveCall.Input.SendAsync(draft.Trim(), paths, saved.Select(image => image.MediaId!).ToArray());

                if (!ReferenceEquals(live, _realtimeVoiceSession)) return;

                if (UserInput == draft)
                    UserInput = string.Empty;

                foreach (var path in paths)
                    AttachedImages.Remove(path);

                foreach (var image in saved)
                    SavedImageReferences.Remove(image);

                NotifySavedImagesChanged();

                if (!string.IsNullOrWhiteSpace(submittedConversation))
                    await RefreshLiveInputHistoryAsync(live, submittedConversation);
            }
            catch (Exception exception)
            {
                _inAppNotificationService.Display(exception.Message);
            }
        }

        private bool CanSubmitDraft()
        {
            if (string.IsNullOrWhiteSpace(UserInput) && !AttachedImages.Any(IsClip))
                return false;

            if (SavedImageReferences.Count > SavedImageLimit)
            {
                _inAppNotificationService.Display($"Select at most {SavedImageLimit} saved images before sending.");

                return false;
            }

            return true;
        }

        private bool RetainUntilAccepted(OutgoingDraft draft) =>
            InteractiveRequested || draft.Selection != null || draft.Paths.Any(IsClip)
            || (draft.Paths.Count + draft.Images.Count > 0 && InputLimits != null);

        private sealed record OutgoingDraft(string Message, List<string> Paths, List<MessageContentItem> Images,
            ImageEditSelection? Selection = null);

        private sealed record SendOptions(VideoUnderstandingOptions? Video, AudioUnderstandingOptions? Audio, bool FastMode, bool Interactive, string[] CodeTools);

        private bool MatchesDraft(OutgoingDraft draft) =>
            draft.Message == UserInput && draft.Images.SequenceEqual(SavedImageReferences) && draft.Paths.SequenceEqual(AttachedImages);

        private async Task<ImageEditSelection?> PrepareDraftSelectionAsync(OutgoingDraft draft, Models.Image.PaintedSelection painted)
        {
            var conversation = CurrentConversation;
            ImageEditSelection selection;
            try
            {
                selection = await PreparePaintedAreaAsync(painted, draft.Images, draft.Paths);
            }
            catch (Exception e)
            {
                if (!_isDisposed) _inAppNotificationService.Display(e.Message);
                return null;
            }

            if (_isDisposed || !ReferenceEquals(conversation, CurrentConversation) || !ReferenceEquals(painted, PaintedArea) || !MatchesDraft(draft))
                return null;

            return selection;
        }

        private bool ValidateSendOptions(SendOptions options)
        {
            if (options.Video != VideoOptions)
            {
                _inAppNotificationService.Display("Video settings changed. Check the processing mode before sending again.");
                return false;
            }

            if (options.Audio != AudioOptions || options.FastMode != FastModeEnabled || options.Interactive != UseInteractive)
            {
                _inAppNotificationService.Display("Model settings changed. Check them before sending again.");
                return false;
            }

            return true;
        }

        private void ClearSubmittedDraft(OutgoingDraft draft, Models.Image.PaintedSelection? painted, bool retainUntilAccepted,
            ConversationViewModel? sendingConversation, string? submittedDraftKey)
        {
            if (retainUntilAccepted && (_isDisposed || !ReferenceEquals(CurrentConversation, sendingConversation)))
            {
                if (submittedDraftKey != null)
                    _composerDrafts?.RemoveAcceptedSelection(submittedDraftKey, draft.Message, draft.Paths, draft.Images, painted);
                return;
            }

            if (painted != null && (!ReferenceEquals(painted, PaintedArea) || !MatchesDraft(draft))) return;
            InteractiveRequested = false;
            if (UserInput == draft.Message) UserInput = string.Empty;
            foreach (var path in draft.Paths) AttachedImages.Remove(path);
            foreach (var image in draft.Images) SavedImageReferences.Remove(image);
            if (ReferenceEquals(painted, PaintedArea)) PaintedArea = null;
            OnPropertyChanged(nameof(AttachedImages));
            NotifySavedImagesChanged();
        }

        private async Task StartRealtimeCallAsync()
        {
            if (!CanStartRealtimeCall || !ReadyToReply() || Interlocked.CompareExchange(ref _composerOperationActive, 1, 0) != 0)
            {
                return;
            }

            CancellationToken callToken = default;
            try
            {
                _voiceDiagnostics.Reset();
                NotifyComposerAvailability();
                voiceEnding = false;

                var lifetime = new CancellationTokenSource();
                callToken = lifetime.Token;
                _realtimeVoiceCts = lifetime;

                if (voiceCallCoordinator != null)
                    await voiceCallCoordinator.AcquireAsync(this, () => CloseRealtimeVoiceSessionAsync("Another voice call started"), callToken);

                await SetRealtimeCallStatusAsync("Connecting", lifetime);
                await DispatchRealtimeCallBindingsAsync();
                callToken.ThrowIfCancellationRequested();
                var prepared = await PrepareConversationAsync("Voice Call", callToken);
                callToken.ThrowIfCancellationRequested();

                if (!prepared || string.IsNullOrWhiteSpace(CurrentConversation?.Id))
                {
                    _inAppNotificationService.Display("Create or select a conversation before starting voice.");
                    await CloseRealtimeVoiceSessionAsync("Conversation unavailable");

                    return;
                }

                await ConnectChatVoiceAsync(lifetime, callToken);
            }
            catch (OperationCanceledException) when (callToken.IsCancellationRequested)
            {
                // End or navigation already owns shutdown for this attempt.
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to start realtime voice call from chat page.");
                _inAppNotificationService.Display($"Voice call failed: {ex.Message}");
                await CloseRealtimeVoiceSessionAsync("Voice call failed");
            }
            finally
            {
                Interlocked.Exchange(ref _composerOperationActive, 0);
                NotifyComposerAvailability();
                await DispatchRealtimeCallBindingsAsync();
            }
        }

        private async Task ConnectChatVoiceAsync(CancellationTokenSource lifetime, CancellationToken callToken)
        {
            var selectedModel = SelectedVoiceModel;
            var platform = selectedModel?.Provider ?? _userSettingsService.Get<string>(UserSettings.RealtimeProvider) ?? "openai";
            _playback.Reset();
            await SetRealtimeCallStatusAsync("Connecting", lifetime);
            callToken.ThrowIfCancellationRequested();

            var connected = selectedModel != null
                ? await _realtimeVoiceSessionService.ConnectVoiceAsync(selectedModel, CurrentConversation.Id!, cancellationToken: callToken)
                : await _realtimeVoiceSessionService.ConnectAsync(platform, CurrentConversation.Id!, callToken);

            if (lifetime.IsCancellationRequested || voiceEnding || _isDisposed)
            {
                await connected.DisposeAsync();

                if (ReferenceEquals(lifetime, _realtimeVoiceCts))
                    await CloseRealtimeVoiceSessionAsync("Startup cancelled");

                return;
            }

            _realtimeVoiceSession = connected;
            await StartConnectedVoiceAsync(connected, selectedModel, lifetime, callToken);
        }

        private async Task StartConnectedVoiceAsync(IRealtimeVoiceSession connected, Gaia.Sdk.Contracts.Dto.Voice.VoiceModelDto? selectedModel,
            CancellationTokenSource lifetime, CancellationToken callToken)
        {
            bool OwnsCall() => !callToken.IsCancellationRequested && !voiceEnding && ReferenceEquals(connected, _realtimeVoiceSession);

            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (OwnsCall())
                    LiveCall.Begin(connected as ILiveVoiceSession,
                        InsightConversationId(), selectedModel);
            });

            if (!OwnsCall())
                return;

            if (!connected.IsOpen)
            {
                await SetRealtimeCallStatusAsync(DisconnectedStatus, lifetime);
                if (!OwnsCall())
                    return;

                _inAppNotificationService.Display("Unable to open realtime voice connection.");
                await CloseRealtimeVoiceSessionAsync("Connection unavailable");

                return;
            }

            await SetRealtimeCallStatusAsync("Configuring", lifetime);
            if (!OwnsCall())
                return;

            var payload = await BuildRealtimeVoiceConfigurePayloadAsync(callToken);
            if (!OwnsCall())
                return;

            await connected.ConfigureAsync(payload, callToken);
            if (!OwnsCall())
                return;

            StartRealtimeCallTimer();

            // Live socket/audio processing must not inherit the view's dispatcher context.
            _ = connected is ILiveVoiceSession
                ? Task.Run(() => ReceiveRealtimeVoiceLoopAsync(connected, callToken), callToken)
                : ReceiveRealtimeVoiceLoopAsync(connected, callToken);
        }

        private string? InsightConversationId() =>
            CurrentConversation is { Fresh: false, ProjectId: null, WorkUpdates: null or "inherit" } chat && string.IsNullOrEmpty(chat.AssistantId)
                ? chat.Id : null;

        private async Task EndRealtimeCallAsync()
        {
            await CloseRealtimeVoiceSessionAsync("User ended voice call");
        }

        private async Task<RealtimeVoiceConfigureOptions> BuildRealtimeVoiceConfigurePayloadAsync(CancellationToken callToken)
        {
            var instructions = CurrentConversation?.Instructions;

            if (string.IsNullOrWhiteSpace(instructions))
            {
                instructions = await ResolveDefaultInstructionsWithFallbackAsync(callToken);
            }

            return new RealtimeVoiceConfigureOptions
            {
                UseAudio = true,
                ClientTransports = LiveCall.ClientTransports,
                DelegationMode = LiveToolHandling.Mode,
                SupportsSubagents = LiveCall.SupportsSubagents,
                SupportsAgentTeams = SelectedVoiceModel?.IsLive == true && await LiveCall.SupportsAgentTeamsAsync(callToken),
                Instructions = string.IsNullOrWhiteSpace(instructions) ? null : instructions.Trim(),
                Tools = BuildRealtimeSelectedTools(),
                Voice = SelectedVoice?.Id ?? _userSettingsService.Get<string>(UserSettings.RealtimeVoice),
                Model = SelectedVoiceModel?.ProviderModel,
            };
        }

        private ToolReference[]? BuildRealtimeSelectedTools()
        {
            if (!_userSettingsService.Get<bool>(UserSettings.ToolsEnabled))
            {
                return null;
            }

            var selectedTools = (_userSettingsService.Get<string>(UserSettings.SelectedTools) ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(GaiaDesktop.Shared.Models.Chat.Interactive.InteractiveTools.Regular).ToArray();

            return selectedTools.Length == 0 ? Array.Empty<ToolReference>() : selectedTools.Select(name => new ToolReference { Name = name }).ToArray();
        }

        private async Task ReceiveRealtimeVoiceLoopAsync(IRealtimeVoiceSession session, CancellationToken cancellationToken)
        {
            try
            {
                while (session.IsOpen)
                {
                    var message = await session.ReceiveAsync(cancellationToken);

                    if (!ReferenceEquals(session, _realtimeVoiceSession))
                        return;

                    if (message.Kind == RealtimeVoiceSessionMessageKind.Close)
                    {
                        await CloseRealtimeVoiceSessionAsync("Server closed realtime voice call", session);

                        return;
                    }

                    await HandleVoiceFrameAsync(session, message);
                }

                // A terminal Live event can end the logical session before a socket Close frame.
                // Only the owning receive loop may release its audio, timer and call lease.
                if (ReferenceEquals(session, _realtimeVoiceSession) && !cancellationToken.IsCancellationRequested)
                    await CloseRealtimeVoiceSessionAsync("Server ended the voice session", session);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                // Live can stop its own receive after a device failure, without a page hangup.
                if (!voiceEnding && !_isDisposed && !cancellationToken.IsCancellationRequested)
                    await CloseRealtimeVoiceSessionAsync("Realtime transport stopped", session);
            }
            catch (Exception ex)
            {
                await HandleVoiceReceiveFailureAsync(session, ex, cancellationToken);
            }
        }

        private async Task HandleVoiceReceiveFailureAsync(IRealtimeVoiceSession session, Exception error, CancellationToken cancellationToken)
        {
            bool StillActive() => ReferenceEquals(session, _realtimeVoiceSession)
                && !cancellationToken.IsCancellationRequested && !voiceEnding && !_isDisposed;

            if (!StillActive())
                return;

            _loggerService.Error(error, "Realtime voice receive loop failed.");

            if (session is ILiveVoiceSession)
            {
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    if (StillActive())
                        LiveCall.ReportFailure(error.Message);
                });
            }

            // Another call may have taken over while the dispatcher was busy.
            if (!StillActive())
                return;

            _inAppNotificationService.Display($"Voice call disconnected: {error.Message}");
            await CloseRealtimeVoiceSessionAsync("Realtime receive loop failed", session);
        }

        private async Task HandleVoiceFrameAsync(IRealtimeVoiceSession session, RealtimeVoiceSessionMessage message)
        {
            if (message.LiveEvent is { } liveEvent && LiveCall.Enabled)
            {
                await ApplyLiveEventAsync(liveEvent);
            }
            else if (message.Kind == RealtimeVoiceSessionMessageKind.Text && message.Text != null)
            {
                await HandleRealtimeVoiceTextMessageAsync(message.Text, session);
            }
            else if (message.Kind == RealtimeVoiceSessionMessageKind.Binary && message.Binary != null)
            {
                _loggerService.Debug($"Received realtime binary payload ({message.Binary.Length} bytes).");
            }
        }

        private async Task ApplyLiveEventAsync(JsonElement value)
        {
            if (voiceEnding && value.TryGetProperty("type", out var type) && type.GetString() == "voice.session.ready")
                return;

            var owner = _realtimeVoiceSession;
            var wasReady = LiveCall.Ready;
            await LiveCall.ApplyAsync(value);

            if (!wasReady && LiveCall.Ready && !LiveCall.UsesRtc && !voiceEnding &&
                owner != null && ReferenceEquals(owner, _realtimeVoiceSession))
                await _realtimeAudioSession.StartRecordingAsync();
        }

        private async Task HandleRealtimeVoiceTextMessageAsync(string data, IRealtimeVoiceSession session)
        {
            JsonElement jsonData;

            try
            {
                jsonData = JsonSerializer.Deserialize<JsonElement>(data, RealtimeJsonOptions);
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Invalid realtime voice JSON received: {ex.Message}");

                return;
            }

            if (!jsonData.TryGetProperty("type", out var typeProperty) || typeProperty.ValueKind != JsonValueKind.String)
            {
                return;
            }

            var type = typeProperty.GetString();

            if (LiveCall.Enabled)
            {
                await ApplyLiveEventAsync(jsonData);

                return;
            }

            if (voiceEnding)
                return;

            var accepted = _playback.Accept(type, jsonData, out var clearOutput);
            if (clearOutput)
                _realtimeAudioSession.ClearPlayer();
            if (!accepted)
                return;

            await DispatchRealtimeVoiceMessageAsync(type, jsonData, session);
        }

        private async Task DispatchRealtimeVoiceMessageAsync(string? type, JsonElement jsonData, IRealtimeVoiceSession session)
        {
            switch (type)
            {
                case "realtime.configured":
                    if (_realtimeVoiceCts is { } lifetime)
                    {
                        await SetRealtimeCallStatusAsync("Ready", lifetime);
                        if (IsCurrentVoiceCall(lifetime))
                            await _realtimeAudioSession.StartRecordingAsync();
                    }
                    break;
                case "conversation.entry.delta":
                    await ApplyRealtimeMessageDeltaAsync(jsonData);
                    break;
                case "conversation.entry.created":
                    await ApplyRealtimeEntryCreatedAsync(jsonData);
                    break;
                case "conversation.entry.content_item.updated":
                    await ApplyRealtimeContentItemUpdatedAsync(jsonData);
                    break;
                case "conversation.entry.completed":
                case "conversation.message.persisted":
                    await ApplyRealtimeCompletedMessageAsync(jsonData);
                    break;
                case "response.output_audio.delta":
                    if (jsonData.TryGetProperty("delta", out var audioDelta) && audioDelta.ValueKind == JsonValueKind.String)
                    {
                        var audioBase64 = audioDelta.GetString();

                        if (!string.IsNullOrWhiteSpace(audioBase64))
                        {
                            await _realtimeAudioSession.PlayAudioFromBase64(audioBase64);
                        }
                    }

                    break;
                case "realtime.response.continuation.waiting_for_playback":
                    if (_realtimeVoiceSession is { } active && _realtimeVoiceCts is { } call)
                        _ = _playback.WaitAsync(jsonData, active, _realtimeAudioSession, _voiceDiagnostics, call.Token);
                    break;
                case "conversation.item.input_audio_transcription.completed":
                    await ApplyRealtimeUserTranscriptCompletedAsync(jsonData);
                    break;
                case "error":
                    await HandleRealtimeVoiceErrorAsync(jsonData, session);
                    break;
            }
        }

        internal async Task HandleRealtimeVoiceErrorAsync(JsonElement error, IRealtimeVoiceSession owner)
        {
            // A transfer can start after the receive loop accepted this message.
            var configuring = RealtimeCallStatus == "Configuring";
            if (voiceEnding || !ReferenceEquals(owner, _realtimeVoiceSession))
                return;

            if (configuring)
            {
                _inAppNotificationService.Display(RealtimeSetupFailure.Describe(error));
                await CloseRealtimeVoiceSessionAsync("Realtime setup failed", owner);
                return;
            }

            _inAppNotificationService.Display(GetRealtimeErrorMessage(error));
        }

        private async Task ApplyRealtimeUserTranscriptCompletedAsync(JsonElement jsonData)
        {
            var transcript = TryGetStringProperty(jsonData, "transcript")?.Trim();

            if (string.IsNullOrWhiteSpace(transcript))
            {
                return;
            }

            var itemId = TryGetStringProperty(jsonData, "item_id");
            var metadata = GetRealtimeTimelineMetadata(jsonData);

            if (metadata.HasTimeline)
            {
                return;
            }

            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (!metadata.HasPlacement && !string.IsNullOrWhiteSpace(itemId) && !_realtimeUserTranscriptItemIds.Add(itemId))
                {
                    return;
                }

                var userMessage = UpsertRealtimeUserTranscript(transcript, metadata);
                newMessageIndex = Messages.IndexOf(userMessage);
                MessageAdded?.Invoke(this, EventArgs.Empty);
            });
        }

        private async Task ApplyRealtimeMessageDeltaAsync(JsonElement jsonData)
        {
            if (!jsonData.TryGetProperty("delta", out var deltaProperty) || deltaProperty.ValueKind != JsonValueKind.String)
            {
                return;
            }

            var delta = deltaProperty.GetString() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(delta))
            {
                return;
            }

            var metadata = GetRealtimeTimelineMetadata(jsonData);

            if (!metadata.HasPlacement)
            {
                return;
            }

            var role = GetRealtimeEntryRole(jsonData, metadata);

            if (string.Equals(role, "user", StringComparison.Ordinal))
            {
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    var existingMessage = FindRealtimeMessage(metadata, "user");
                    var existingText = existingMessage?.Content?.FirstOrDefault(item => item.Type == "text" && (string.IsNullOrEmpty(metadata.ContentItemId) || item.ContentItemId == metadata.ContentItemId))?.Text ?? string.Empty;
                    UpsertRealtimeUserTranscript(existingText + delta, metadata);
                    MessageAdded?.Invoke(this, EventArgs.Empty);
                });

                return;
            }

            if (!string.Equals(role, AssistantRole, StringComparison.Ordinal) || !IsStreamingEnabled)
            {
                return;
            }

            var contentType = string.Equals(TryGetStringProperty(jsonData, "contentType"), IntermediateTextType, StringComparison.Ordinal) ? IntermediateTextType : "text";

            if (string.Equals(contentType, IntermediateTextType, StringComparison.Ordinal) && metadata.ContentItemId?.StartsWith("subagent_update_", StringComparison.Ordinal) != true && !_userSettingsService.Get<bool>(UserSettings.ShowIntermediateMessages))
            {
                return;
            }

            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                ApplyAssistantContentDelta(contentType, delta, metadata.ContentItemId, metadata: metadata);
                MessageAdded?.Invoke(this, EventArgs.Empty);
            });
        }

        private async Task ApplyRealtimeEntryCreatedAsync(JsonElement jsonData)
        {
            var metadata = GetRealtimeTimelineMetadata(jsonData);

            if (!metadata.HasPlacement)
            {
                return;
            }

            var role = GetRealtimeEntryRole(jsonData, metadata);
            var text = TryGetRealtimeEntryText(jsonData)?.Trim();
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                var existingMessage = FindRealtimeMessage(metadata, role);

                if (existingMessage != null)
                {
                    ApplyRealtimeMetadata(existingMessage, metadata);

                    return;
                }

                if (string.IsNullOrWhiteSpace(text))
                {
                    return;
                }

                if (string.Equals(role, "user", StringComparison.Ordinal))
                {
                    UpsertRealtimeUserTranscript(text, metadata);
                    MessageAdded?.Invoke(this, EventArgs.Empty);

                    return;
                }

                if (string.Equals(role, AssistantRole, StringComparison.Ordinal))
                {
                    SetAssistantContentText("text", text, metadata.ContentItemId, metadata);
                    MessageAdded?.Invoke(this, EventArgs.Empty);
                }
            });
        }

        private async Task ApplyRealtimeContentItemUpdatedAsync(JsonElement jsonData)
        {
            var metadata = GetRealtimeTimelineMetadata(jsonData);

            if (!metadata.HasPlacement)
            {
                return;
            }

            var role = GetRealtimeEntryRole(jsonData, metadata);

            if (string.Equals(role, "user", StringComparison.Ordinal))
            {
                var text = TryGetRealtimeContentItemText(jsonData)?.Trim();

                if (string.IsNullOrWhiteSpace(text))
                {
                    return;
                }

                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    var userMessage = UpsertRealtimeUserTranscript(text, metadata);
                    newMessageIndex = Messages.IndexOf(userMessage);
                    MessageAdded?.Invoke(this, EventArgs.Empty);
                });

                return;
            }

            if (!string.Equals(role, AssistantRole, StringComparison.Ordinal) || !jsonData.TryGetProperty("contentItem", out var contentItemProperty) || contentItemProperty.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            var contentItem = JsonSerializer.Deserialize<MessageContentItem>(contentItemProperty.GetRawText(), RealtimeJsonOptions);

            if (contentItem == null)
            {
                return;
            }

            if (IsHiddenRealtimeToolInvocation(contentItem))
            {
                return;
            }

            contentItem.ContentItemId ??= metadata.ContentItemId;

            if (string.Equals(contentItem.Type, IntermediateTextType, StringComparison.Ordinal) && !contentItem.IsSubagentProgressUpdate && !_userSettingsService.Get<bool>(UserSettings.ShowIntermediateMessages))
            {
                return;
            }

            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (string.Equals(contentItem.Type, "text", StringComparison.Ordinal) || string.Equals(contentItem.Type, IntermediateTextType, StringComparison.Ordinal) || string.Equals(contentItem.Type, ReasoningTextType, StringComparison.Ordinal))
                {
                    SetAssistantContentText(contentItem.Type, contentItem.Text ?? string.Empty, contentItem.ContentItemId, metadata);
                }
                else
                {
                    UpsertAssistantContentItem(contentItem, metadata);
                }

                MessageAdded?.Invoke(this, EventArgs.Empty);
            });
        }

        private async Task ApplyRealtimeIntermediateCompletedAsync(JsonElement jsonData)
        {
            if ((!jsonData.TryGetProperty("content", out var contentProperty) || contentProperty.ValueKind != JsonValueKind.Array) && (!jsonData.TryGetProperty("message", out var messageProperty) || !messageProperty.TryGetProperty("content", out contentProperty) || contentProperty.ValueKind != JsonValueKind.Array))
            {
                return;
            }

            var contentItems = JsonSerializer.Deserialize<List<MessageContentItem>>(contentProperty.GetRawText(), RealtimeJsonOptions) ?? new List<MessageContentItem>();
            var metadata = GetRealtimeTimelineMetadata(jsonData);
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                foreach (var contentItem in contentItems.Where(item => item.Type == IntermediateTextType && !string.IsNullOrWhiteSpace(item.Text)))
                {
                    SetAssistantContentText(IntermediateTextType, contentItem.Text!, contentItem.ContentItemId, metadata);
                }

                MessageAdded?.Invoke(this, EventArgs.Empty);
            });
        }

        private async Task ApplyRealtimeToolInvocationAsync(JsonElement jsonData)
        {
            if (!jsonData.TryGetProperty("toolInvocation", out var toolInvocationProperty) || toolInvocationProperty.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            var contentItem = JsonSerializer.Deserialize<MessageContentItem>(toolInvocationProperty.GetRawText(), RealtimeJsonOptions);

            if (contentItem == null)
            {
                return;
            }

            if (IsHiddenRealtimeToolInvocation(contentItem))
            {
                return;
            }

            var metadata = GetRealtimeTimelineMetadata(jsonData);
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                UpsertAssistantContentItem(contentItem, metadata);
                MessageAdded?.Invoke(this, EventArgs.Empty);
            });
        }

        private async Task ApplyRealtimeCompletedMessageAsync(JsonElement jsonData)
        {
            if (!jsonData.TryGetProperty("message", out var messageProperty) || messageProperty.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            var message = JsonSerializer.Deserialize<ChatMessageDto>(messageProperty.GetRawText(), RealtimeJsonOptions);

            if (message?.Content == null)
            {
                return;
            }

            var metadata = GetRealtimeTimelineMetadata(jsonData);
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                CompleteRealtimeMessage(message, metadata);
                MessageAdded?.Invoke(this, EventArgs.Empty);
            });
        }

        private void CompleteRealtimeMessage(ChatMessageDto message, RealtimeTimelineMetadata? metadata = null)
        {
            message.ConversationSources = VisibleSources(message.ConversationSources);

            var existingMessage = !string.IsNullOrWhiteSpace(message.Id) ? Messages.FirstOrDefault(item => item.Id == message.Id) : null;
            var realtimeMessage = metadata?.HasPlacement == true ? FindRealtimeMessage(metadata, message.Role) : null;
            var targetMessage = existingMessage ?? realtimeMessage;

            if (targetMessage == null && metadata?.HasPlacement != true && _activeRunAssistantMessage != null && Messages.Contains(_activeRunAssistantMessage))
            {
                targetMessage = _activeRunAssistantMessage;
            }

            if (targetMessage == null)
            {
                targetMessage = _chatMessageViewModelFactory.CreateViewModelFromDto(message);

                if (metadata?.HasPlacement == true)
                {
                    ApplyRealtimeMetadata(targetMessage, metadata);
                    InsertRealtimeMessage(targetMessage, metadata);
                }
                else
                {
                    Messages.Add(targetMessage);
                }
            }
            else
            {
                targetMessage.PersistedSequence = message.Sequence ?? targetMessage.PersistedSequence;
                targetMessage.ConversationSources = message.ConversationSources ??
                    (CanShowSources && targetMessage.Id == message.Id ? targetMessage.ConversationSources : null);
                targetMessage.WebSources = message.WebSources?.Clone() ?? (targetMessage.Id == message.Id ? targetMessage.WebSources : null);
                targetMessage.Id = message.Id ?? targetMessage.Id;
                targetMessage.ConversationId = message.ConversationId ?? CurrentConversation.Id ?? string.Empty;
                targetMessage.Role = message.Role;
                targetMessage.Content = new ObservableCollection<MessageContentItem>(message.Content);
            }

            ApplyRealtimeMetadata(targetMessage, metadata);
            targetMessage.IsTransientRunMessage = false;
            ObserveSummary();

            if (string.Equals(targetMessage.Role, AssistantRole, StringComparison.Ordinal))
            {
                SetActiveRunAssistantMessage(null);
            }

            newMessageIndex = Messages.IndexOf(targetMessage);
        }

        private async void OnRealtimeAudioChunkCaptured(byte[] pcm16Array) => await SendCapturedRealtimeAudioAsync(pcm16Array);

        private async Task SendCapturedRealtimeAudioAsync(byte[] pcm16Array)
        {
            var session = _realtimeVoiceSession;
            var lifetime = _realtimeVoiceCts;

            if (session == null || !session.IsOpen || RealtimeCallStatus != "Ready" || voiceEnding)
            {
                return;
            }

            try
            {
                await session.SendAudioAsync(pcm16Array, lifetime?.Token ?? CancellationToken.None);
            }
            catch (Exception ex)
            {
                if (!ReferenceEquals(session, _realtimeVoiceSession) || !ReferenceEquals(lifetime, _realtimeVoiceCts) || voiceEnding || _isDisposed)
                    return;

                if (ex is OperationCanceledException && lifetime?.IsCancellationRequested == true)
                    return;

                var reported = false;
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    reported = ReportCaptureFailure(session, lifetime, ex);
                });

                if (reported && session is ILiveVoiceSession)
                    await CloseRealtimeVoiceSessionAsync("capture_send_failed", session);
            }
        }

        private bool ReportCaptureFailure(IRealtimeVoiceSession session, CancellationTokenSource? lifetime, Exception ex)
        {
            // End/new Start may complete while this dispatcher work is queued.
            if (!ReferenceEquals(session, _realtimeVoiceSession) || !ReferenceEquals(lifetime, _realtimeVoiceCts) || voiceEnding || _isDisposed)
                return false;

            _voiceDiagnostics.Report(VoiceFailureComponent.CaptureSend, ex);

            if (session is ILiveVoiceSession)
                LiveCall.ReportFailure("The microphone connection failed. The call has ended.");
            else
                _loggerService.Warn($"Failed to send realtime audio chunk: {ex.Message}");

            return true;
        }

        private async Task CloseRealtimeVoiceSessionAsync(string reason, IRealtimeVoiceSession? expectedSession = null)
        {
            var session = _realtimeVoiceSession;
            var cts = _realtimeVoiceCts;

            if (expectedSession != null && !ReferenceEquals(expectedSession, session))
                return;

            voiceEnding = true;
            _playback.Reset();
            _realtimeAudioSession.SetMicrophoneMuted(true);
            _realtimeAudioSession.StopRecording();
            _realtimeAudioSession.ClearPlayer();
            await voiceCloseGate.WaitAsync();

            try
            {
                bool OwnsCapturedCall() => ReferenceEquals(session, _realtimeVoiceSession) && ReferenceEquals(cts, _realtimeVoiceCts);

                if (!OwnsCapturedCall())
                    return;

                StopRealtimeCallTimer();

                if (session == null)
                    cts?.Cancel();

                Exception? cleanupFailure = null;

                try
                {
                    if (session != null)
                    {
                        cleanupFailure = await CloseCapturedCallAsync(session, cts, reason, OwnsCapturedCall);
                    }
                }
                finally
                {
                    cts?.Dispose();

                    if (OwnsCapturedCall())
                    {
                        _realtimeVoiceSession = null;
                        _realtimeVoiceCts = null;
                        await _dispatcherService.RunOnUIThreadAsync(() =>
                        {
                            ResetClosedCall(session, cleanupFailure);
                        });
                    }
                }
            }
            finally
            {
                voiceCloseGate.Release();
            }
        }

        private async Task<Exception?> CloseCapturedCallAsync(IRealtimeVoiceSession session, CancellationTokenSource? cts,
            string reason, Func<bool> ownsCapturedCall)
        {
            Exception? cleanupFailure = null;
            try
            {
                if (session is ILiveVoiceSession)
                    await ReportFinalPlaybackAsync(ownsCapturedCall);

                // A failed best-effort report must not spend the End/Close budget.
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                await session.CloseAsync(reason, timeout.Token);
            }
            catch
            { /* Local stop and disposal must finish even if remote close is uncertain. */
            }
            finally
            {
                cts?.Cancel();

                try
                {
                    await session.DisposeAsync();
                }
                catch (Exception exception)
                {
                    cleanupFailure = exception;

                    if (ownsCapturedCall())
                        _voiceDiagnostics.Report(VoiceFailureComponent.Cleanup, exception);
                }
            }

            return cleanupFailure;
        }

        private async Task ReportFinalPlaybackAsync(Func<bool> ownsCapturedCall)
        {
            using var reportTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));

            try
            {
                // Snapshot/enqueue progress before stopping RTC tracks; stop locally
                // before waiting for any remote write or final-report deadline.
                var report = LiveCall.ReportFinalPlaybackAsync(reportTimeout.Token);
                LiveCall.StopAudio();
                await report.WaitAsync(reportTimeout.Token);
            }
            catch (Exception exception)
            {
                if (ownsCapturedCall())
                {
                    LiveCall.StopAudio();
                    _voiceDiagnostics.Report(VoiceFailureComponent.Cleanup, exception);
                }
            }
        }

        private void ResetClosedCall(IRealtimeVoiceSession? session, Exception? cleanupFailure)
        {
            // A new call may be installed while this terminal update waits for the UI.
            if (_realtimeVoiceSession != null || _realtimeVoiceCts != null)
                return;

            if (cleanupFailure != null && session is ILiveVoiceSession)
                LiveCall.ReportFailure("The call ended, but local cleanup could not complete.");
            else if (LiveCall.Enabled)
                LiveCall.StopAudio();

            RealtimeCallStatus = DisconnectedStatus;
            RealtimeCallDurationText = "00:00";
            voiceEnding = false;
            voiceCallCoordinator?.Release(this);
            UpdateRealtimeCallBindings();
        }

        private void StartRealtimeCallTimer()
        {
            StopRealtimeCallTimer();
            var startedAt = DateTimeOffset.UtcNow;
            var timer = new CancellationTokenSource();
            var token = timer.Token;
            _realtimeDurationCts = timer;
            _ = Task.Run(() => RunRealtimeCallTimerAsync(startedAt, token), token);
        }

        private async Task RunRealtimeCallTimerAsync(DateTimeOffset startedAt, CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var elapsed = DateTimeOffset.UtcNow - startedAt;
                var formatted = $"{(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    if (!cancellationToken.IsCancellationRequested)
                        RealtimeCallDurationText = formatted;
                });

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        private void StopRealtimeCallTimer()
        {
            var timer = Interlocked.Exchange(ref _realtimeDurationCts, null);
            timer?.Cancel();
            timer?.Dispose();
        }

        private bool IsCurrentVoiceCall(CancellationTokenSource lifetime) =>
            !voiceEnding && !_isDisposed && !lifetime.IsCancellationRequested && ReferenceEquals(lifetime, _realtimeVoiceCts);

        private Task SetRealtimeCallStatusAsync(string status, CancellationTokenSource lifetime)
        {
            return _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (IsCurrentVoiceCall(lifetime))
                    RealtimeCallStatus = status;
            });
        }

        private Task DispatchRealtimeCallBindingsAsync()
        {
            return _dispatcherService.RunOnUIThreadAsync(UpdateRealtimeCallBindings);
        }

        private void UpdateRealtimeCallBindings()
        {
            OnPropertyChanged(nameof(CanStartRealtimeCall));
            OnPropertyChanged(nameof(CanEndRealtimeCall));
            OnPropertyChanged(nameof(IsRealtimeCallActive));
            OnPropertyChanged(nameof(IsRealtimeCallPanelVisible));
            OnPropertyChanged(nameof(RealtimeCallProviderLabel));
            OnPropertyChanged(nameof(RealtimeCallVoiceLabel));
            OnPropertyChanged(nameof(RealtimeCallStatusSummary));
            StartRealtimeCallCommand?.NotifyCanExecuteChanged();
            EndRealtimeCallCommand?.NotifyCanExecuteChanged();
        }

        private static string? TryGetStringProperty(JsonElement element, string propertyName)
        {
            return element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String ? property.GetString() : null;
        }

        private static int? TryGetIntProperty(JsonElement element, string propertyName)
        {
            return element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out var value) ? value : null;
        }

        private static string GetRealtimeErrorMessage(JsonElement jsonData)
        {
            if (jsonData.TryGetProperty("data", out var dataProperty) && dataProperty.ValueKind == JsonValueKind.String)
            {
                return dataProperty.GetString() ?? "Realtime voice error.";
            }

            return "Realtime voice error.";
        }

        private async Task<bool> PrepareConversationAsync(string message, CancellationToken cancellationToken)
        {
            var conversation = CurrentConversation;

            if (conversation == null)
            {
                _inAppNotificationService.Display("No conversation set");

                return false;
            }

            var discussion = _discussion;
            if (discussion != null && (conversation.Id != null || !discussion.Current))
                return false;

            var title = string.IsNullOrWhiteSpace(message) ? "New Chat" : message[..Math.Min(message.Length, 30)];
            if (conversation.Id != null)
            {
                return await PrepareExistingConversationAsync(conversation, title);
            }

            if (string.IsNullOrWhiteSpace(conversation.Instructions))
            {
                conversation.Instructions = await ResolveDefaultInstructionsWithFallbackAsync(cancellationToken) ?? string.Empty;
            }

            if (_isDisposed || !ReferenceEquals(conversation, CurrentConversation))
                return false;

            if (discussion != null && (!await CheckDiscussionAsync(discussion, conversation) || UserInput != message))
                return false;

            cancellationToken.ThrowIfCancellationRequested();
            var newConversation = await _conversationService.CreateConversationAsync(new CreateConversationParams
            {
                Title = discussion == null ? title : "Insight discussion",
                Model = conversation.Model,
                Instructions = conversation.Instructions,
                // An explicit null prevents a project's default assistant from taking over.
                AssistantId = discussion == null ? conversation.AssistantId : discussion.Scope.AssistantId,
                ProjectId = discussion?.Scope.ProjectId,
                Fresh = discussion == null ? conversation.Fresh : false,
                WorkUpdates = conversation.WorkUpdates,
                Delegation = conversation.Delegation
            });

            return AcceptNewConversation(conversation, newConversation, discussion);
        }

        private async Task<bool> PrepareExistingConversationAsync(ConversationViewModel conversation, string title)
        {
            if (conversation.ProjectId != null && conversation.Title == "New chat"
                && conversation.LatestMessageSequence.GetValueOrDefault() == 0 && Messages.Count == 0)
            {
                var updated = await _conversationService.UpdateConversationAsync(new UpdateConversationParams { Id = conversation.Id!, Title = title });
                if (_isDisposed || !ReferenceEquals(conversation, CurrentConversation))
                    return false;

                if (updated)
                    conversation.Title = title;
                else
                    _inAppNotificationService.Display("The chat title could not be updated.");
            }
            return true;
        }

        private bool AcceptNewConversation(ConversationViewModel conversation, Conversation? newConversation, Insights.InsightDiscussion? discussion)
        {
            if (_isDisposed || !ReferenceEquals(conversation, CurrentConversation))
                return false;

            if (newConversation == null && discussion != null)
            {
                _inAppNotificationService.Display("GAIA could not confirm the new chat. No message was sent. Check Chats before trying again.");
                return false;
            }

            if (newConversation == null)
                throw new InvalidOperationException("GAIA did not return the newly created conversation.");

            if (discussion != null && !AcceptDiscussionConversation(discussion, newConversation))
                return false;

            conversation.Id = newConversation.Id;
            conversation.UpdateFromDto(ConversationDto.FromConversation(newConversation));
            Coding?.BindSavedConversation(conversation);
            OnPropertyChanged(nameof(CanInspectConversation));
            OnPropertyChanged(nameof(CanDelegateInActivity));
            _ = StartSubagentRecoveryAsync();
            conversation.Title = newConversation.Title;
            return true;
        }

        private async Task<string?> ResolveDefaultInstructionsWithFallbackAsync(CancellationToken cancellationToken)
        {
            var resolution = await _defaultPromptResolver.ResolveAsync();
            cancellationToken.ThrowIfCancellationRequested();

            switch (resolution.Status)
            {
                case DefaultPromptResolutionStatus.Resolved:
                    return string.IsNullOrWhiteSpace(resolution.Instructions) ? null : resolution.Instructions.Trim();
                case DefaultPromptResolutionStatus.MissingVariables:
                    _inAppNotificationService.Display("Default instructions need variable values. Update them in Settings; this operation will continue without the template.");
                    break;
                case DefaultPromptResolutionStatus.Deleted:
                    _inAppNotificationService.Display("The default prompt is no longer available and was cleared.");
                    break;
                case DefaultPromptResolutionStatus.Unavailable:
                    _inAppNotificationService.Display("Default instructions could not be loaded. Check your connection; this operation will continue without the template.");
                    break;
            }

            return null;
        }

        private sealed class MediaDeliveryRetryState
        {
            public string? AttemptedUrl;
        }

        private async Task RefreshExpiredMediaUrlsAsync(IEnumerable<MessageContentItem> content)
        {
            foreach (var item in content.Where(item => !string.IsNullOrWhiteSpace(item.MediaId) && (string.IsNullOrWhiteSpace(item.Url) || !item.UrlExpiresAt.HasValue || item.UrlExpiresAt <= DateTimeOffset.UtcNow.AddSeconds(30))))
            {
                await RefreshMediaItemAsync(item);
            }
        }

        public async Task<bool> RefreshMediaAfterDeliveryFailureAsync(MessageContentItem item)
        {
            if (string.IsNullOrWhiteSpace(item.MediaId))
                return false;

            var retryState = _mediaDeliveryRetries.GetOrCreateValue(item);
            lock (retryState)
            {
                if (string.Equals(retryState.AttemptedUrl, item.Url, StringComparison.Ordinal))
                    return false;

                retryState.AttemptedUrl = item.Url;
            }

            return await RefreshMediaItemAsync(item);
        }

        public void MarkMediaDeliverySucceeded(MessageContentItem item)
        {
            if (!_mediaDeliveryRetries.TryGetValue(item, out var retryState))
                return;

            lock (retryState)
            {
                retryState.AttemptedUrl = null;
            }
        }

        public async Task<Uri?> GetFreshMediaUriAsync(MessageContentItem item)
        {
            if (!string.IsNullOrWhiteSpace(item.MediaId) && (item.DeliveryUri == null || !item.UrlExpiresAt.HasValue || item.UrlExpiresAt <= DateTimeOffset.UtcNow.AddSeconds(30)))
            {
                await RefreshMediaItemAsync(item);
            }

            return item.DeliveryUri;
        }

        private async Task<bool> RefreshMediaItemAsync(MessageContentItem item)
        {
            if (string.IsNullOrWhiteSpace(item.MediaId))
                return false;

            try
            {
                var mediaId = item.MediaId;
                var refresh = _mediaRefreshes.GetOrAdd(mediaId, LoadMediaForRefreshAsync);
                Gaia.Sdk.Contracts.Dto.Media.MediaDto? media;

                try
                {
                    media = await refresh;
                }
                finally
                {
                    if (_mediaRefreshes.TryGetValue(mediaId, out var current) && ReferenceEquals(current, refresh))
                    {
                        _mediaRefreshes.TryRemove(mediaId, out _);
                    }
                }

                if (media == null)
                    return false;

                item.Url = media.SignedUrl;
                item.UrlExpiresAt = media.SignedUrlExpiresAt;

                return true;
            }
            catch (Exception error)
            {
                _loggerService.Warn($"Failed to refresh media {item.MediaId}: {error.Message}");

                return false;
            }
        }

        private async Task<Gaia.Sdk.Contracts.Dto.Media.MediaDto?> LoadMediaForRefreshAsync(string mediaId)
        {
            // History, delivery retries and opens can share this request across conversation changes.
            return await _mediaService.GetAsync(mediaId, CancellationToken.None);
        }

        private async Task SendChatRequest(OutgoingDraft draft, SendOptions options, Func<Task>? onAccepted)
        {
            var conversationId = CurrentConversation.Id;

            if (string.IsNullOrWhiteSpace(conversationId))
            {
                _inAppNotificationService.Display("The conversation could not be created. Please try again.");

                return;
            }

            IsTyping = true;

            var userMessageViewModel = CreateSubmittedMessage(draft);

            _currentRunId = null;
            Messages.Add(userMessageViewModel);

            var model = CurrentConversation.Model ?? SelectedModel;
            var assistantMessageViewModel = CreateTemporaryAssistantMessage();
            Messages.Add(assistantMessageViewModel);
            SetActiveRunAssistantMessage(assistantMessageViewModel);
            newMessageIndex = Messages.IndexOf(assistantMessageViewModel);

            var accepted = false;
            async Task ConfirmAcceptedAsync(Func<Task> callback)
            {
                accepted = true;
                await callback();
            }
            var completedWithAssistantMessage = false;
            DefaultChatRequest? placementRequest = null;
            ComputerChatTarget? placementTarget = null;
            CancellationTokenSource? upload = null;

            try
            {
                var modelInstructions = CurrentConversation.Instructions ?? "";
                var apiMessages = await MapMessagesToApiMessagesAsync();
                var chatSettings = _chatSettingsFactory.CreateChatSettings();
                var chatRequestBuilder = _chatRequestBuilderFactory.GetBuilder();
                var chatRequest = chatRequestBuilder.BuildChatRequest(model, modelInstructions, apiMessages, chatSettings, conversationId);

                if (chatRequest is DefaultChatRequest nativeRequest)
                {
                    nativeRequest.Interactive = options.Interactive && UseInteractive;
                    nativeRequest.ImageEditSelection = draft.Selection;
                    nativeRequest.VideoUnderstanding = options.Video;
                    nativeRequest.AudioUnderstanding = options.Audio;
                    nativeRequest.FastMode = options.FastMode;
                    upload = BeginClipUpload(nativeRequest, draft.Paths);
                    if (onAccepted != null)
                        nativeRequest.OnRunAccepted = () => ConfirmAcceptedAsync(onAccepted);
                    (placementRequest, placementTarget) = ApplyComputerPlacement(nativeRequest, conversationId);
                    ApplyToolAvailability(nativeRequest, model);
                    ConfigureCodeTools(nativeRequest, options.CodeTools);
                }

                if (IsStreamingEnabled)
                {
                    completedWithAssistantMessage = await PresentStreamedChatAsync((DefaultChatRequest)chatRequest);
                }
                else
                {
                    completedWithAssistantMessage = await PresentChatResultAsync((DefaultChatRequest)chatRequest, assistantMessageViewModel);
                }
            }
            catch (OperationCanceledException) when (upload?.IsCancellationRequested == true)
            {
                Messages.Remove(assistantMessageViewModel);
                if (!_isDisposed) _inAppNotificationService.Display("Upload cancelled. Send again to resume.");
            }
            catch (OperationCanceledException ex)
            {
                await UpdateErrorMessageAsync("Operation timed out / cancelled. Please try again.", ex.Message);
            }
            catch (Exception ex)
            {
                await UpdateErrorMessageAsync("Sorry, an error occurred.", ex.Message);
            }
            finally
            {
                EndClipUpload(upload);
                upload?.Dispose();
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    FinishSend(userMessageViewModel, onAccepted != null && !accepted, placementRequest, placementTarget, completedWithAssistantMessage);
                });
            }
        }

        private (DefaultChatRequest? Request, ComputerChatTarget? Target) ApplyComputerPlacement(DefaultChatRequest nativeRequest, string conversationId)
        {
            if (_computerTarget is { } target && (target.ConversationId is null || target.ConversationId == conversationId))
            {
                nativeRequest.ComputerId = target.ComputerId;
                nativeRequest.WorkspaceIds = target.WorkspaceId is { } workspace ? [workspace] : null;
                _computerTarget = target with { ConversationId = conversationId };
                return (nativeRequest, _computerTarget);
            }

            return (null, null);
        }

        private ChatMessageViewModel CreateSubmittedMessage(OutgoingDraft draft)
        {
            var userMessageViewModel = CreateNewUserMessage(draft.Message, draft.Paths);
            if (draft.Selection != null)
            {
                // The source comes first and remaining saved references keep their composer order.
                for (int i = 0; i < draft.Images.Count; i++)
                    userMessageViewModel.Content.Insert(i + 1, draft.Images[i]);
            }
            else
            {
                foreach (var image in draft.Images)
                    userMessageViewModel.Content.Add(image);
            }

            return userMessageViewModel;
        }

        private async Task<bool> PresentChatResultAsync(DefaultChatRequest request, ChatMessageViewModel assistantMessageViewModel)
        {
            ChatResponseDto botChatResponseDto = await GenerateChatResponseAsync(request);

            if (botChatResponseDto.Pause != null)
            {
                await PresentRunPauseAsync(botChatResponseDto.Pause);
                return false;
            }

            if (botChatResponseDto.Failure != null)
            {
                await PresentRunFailureAsync(botChatResponseDto.Failure);

                return false;
            }

            if (botChatResponseDto.PendingApproval != null && !string.IsNullOrWhiteSpace(botChatResponseDto.RunId))
            {
                var approvalMessage = CreateToolApprovalMessage(botChatResponseDto.RunId, botChatResponseDto.PendingApproval, botChatResponseDto.LatestSequence);
                AddOrReplaceApprovalMessage(approvalMessage);

                return false;
            }

            if (botChatResponseDto.Content == null) return false;

            var botChatMessageDto = new ChatMessageDto
            {
                Id = botChatResponseDto.MessageId ?? string.Empty,
                WebSources = botChatResponseDto.WebSources,
                ConversationSources = VisibleSources(botChatResponseDto.ConversationSources),
                Sequence = botChatResponseDto.Sequence,
                RunId = botChatResponseDto.RunId ?? _currentRunId,
                Role = botChatResponseDto.Role,
                Content = botChatResponseDto.Content,
                ConversationId = CurrentConversation.Id ?? string.Empty
            };
            // Replace the streamed placeholder with the canonical server DTO so the
            // final message ID and content representation stay authoritative.
            var botMessageViewModel = _chatMessageViewModelFactory.CreateViewModel<ChatMessageViewModel>(botChatMessageDto);
            botMessageViewModel.SourceRunId = botChatResponseDto.RunId;
            var placeholder = Messages.IndexOf(assistantMessageViewModel);
            if (placeholder < 0)
                return false;
            Messages[placeholder] = botMessageViewModel;
            newMessageIndex = placeholder;
            SetActiveRunAssistantMessage(botMessageViewModel);
            NotifyReply(_appNotificationService, botChatMessageDto, _loggerService.Warn);
            return true;
        }

        // The reply is already saved. Toast registration or delivery can fail independently.
        internal static void NotifyReply(IAppNotificationService notifications, ChatMessageDto reply, Action<string> warn)
        {
            var text = ChatContentText.CombineText(reply.Content);
            var target = string.IsNullOrWhiteSpace(reply.ConversationId)
                ? AppNotificationTarget.NotificationsFeed : AppNotificationTarget.Conversation(reply.ConversationId);
            try
            {
                notifications.ShowNotification("New Message", string.IsNullOrWhiteSpace(text) ? "No message received" : text, target);
            }
            catch (Exception error) when (error is InvalidOperationException or UnauthorizedAccessException
                or System.Runtime.InteropServices.COMException or ArgumentException)
            {
                warn("The reply was received, but Windows could not show a notification.");
            }
        }

        private async Task<bool> PresentStreamedChatAsync(DefaultChatRequest request)
        {
            // Streaming: the UI will be updated via OnChatMessageReceived event
            await GenerateChatResponseStreamAsync(request);
            return _activeApprovalMessage == null && _pausedRun == null;
        }

        private void ConfigureCodeTools(DefaultChatRequest request, string[] requested)
        {
            if (Coding == null || request.SuppressClientTools || requested.Length == 0) return;

            var conversation = CurrentConversation;
            var allowed = Coding.ConfirmTools(conversation, requested);
            if (allowed.Length == 0) return;

            var version = _approvalContextVersion;
            request.CodeTools = allowed;
            request.ConfirmCodeToolsAsync = async () =>
            {
                string[] confirmed = [];
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    if (IsCurrentResponse(version, request.ChatId))
                        confirmed = Coding.ConfirmTools(conversation, allowed);
                });
                return confirmed;
            };
        }

        private void ApplyToolAvailability(DefaultChatRequest nativeRequest, string model)
        {
            nativeRequest.SuppressClientTools = IsAssistantChat || _modelManagerService.FindModel(model)?.SupportsConversationalImageEditing == true;
            nativeRequest.SuppressImageEditing = _modelManagerService.FindModel(model)?.SupportsTools != true || _editingCapabilities?.Enabled != true || _imageDiscoveryFailed;
        }

        private void FinishSend(ChatMessageViewModel userMessageViewModel, bool discardUserMessage,
            DefaultChatRequest? placementRequest, ComputerChatTarget? placementTarget, bool completedWithAssistantMessage)
        {
            IsTyping = false;
            if (discardUserMessage) Messages.Remove(userMessageViewModel);

            if (placementRequest?.RunAccepted == true && placementTarget is not null && ReferenceEquals(_computerTarget, placementTarget))
                _computerTarget = placementTarget with { WorkspaceId = null };

            if (completedWithAssistantMessage)
                MarkActiveRunAssistantMessageComplete();
        }

        private ComputerChatTarget? _computerTarget;

        public ComputerChatTarget? ComputerTarget => _computerTarget;

        public void SetComputerTarget(ComputerChatTarget? target) => _computerTarget = target;

        private async Task<ChatResponseDto> GenerateChatResponseAsync(DefaultChatRequest chatRequest)
        {
            return await Task.Run(async () => await _runService.SendMessageAsync(chatRequest));
        }

        private async Task<string> GenerateChatResponseStreamAsync(DefaultChatRequest chatRequest)
        {
            return await Task.Run(async () => await _runService.SendMessageStreamAsync(chatRequest));
        }

        private ToolApprovalMessageViewModel CreateToolApprovalMessage(string runId, PendingRunApprovalDto pendingApproval, int? latestSequence)
        {
            var approvalMessage = new ToolApprovalMessageViewModel(runId, pendingApproval, latestSequence);
            approvalMessage.ConversationId = CurrentConversation.Id ?? string.Empty;
            approvalMessage.ConfigureActions(ProcessToolApprovalDecisionAsync, json => _windowsService.CopyToClipboard(json), RecoverApprovalDecisionAsync);

            return approvalMessage;
        }

        private void AddOrReplaceApprovalMessage(ToolApprovalMessageViewModel approvalMessage)
        {
            if (!AcceptApprovalRevision(approvalMessage))
                return;

            if (!RememberApprovalContext(approvalMessage))
                return;

            ApplyKnownApprovalSubmission(approvalMessage);

            var existing = Messages.OfType<ToolApprovalMessageViewModel>().FirstOrDefault(item => item.RunId == approvalMessage.RunId && item.ConversationId == approvalMessage.ConversationId && item.Approval.ApprovalRequestId == approvalMessage.Approval.ApprovalRequestId);

            if (existing != null)
            {
                UpdateExistingApproval(existing, approvalMessage);

                return;
            }

            if (approvalMessage.ShowApprovalForm)
                RenderTimings?.Approval(approvalMessage.RunId, approvalMessage.Approval.ApprovalRequestId);

            foreach (var previous in Messages.OfType<ToolApprovalMessageViewModel>().Where(item => item.RunId == approvalMessage.RunId && item.ConversationId == approvalMessage.ConversationId && item.Approval.ApprovalRequestId != approvalMessage.Approval.ApprovalRequestId))
            {
                previous.MarkDecisionResolved();
                _runService.CompleteApprovalRecovery(previous.RunId, previous.Approval.ApprovalRequestId);
            }

            if (newMessageIndex >= 0 && newMessageIndex < Messages.Count && IsEmptyAssistantMessage(Messages[newMessageIndex]))
            {
                Messages[newMessageIndex] = approvalMessage;
                SetActiveRunAssistantMessage(null);
                _activeApprovalMessage = approvalMessage.IsPending ? approvalMessage : null;
                newMessageIndex = Messages.IndexOf(approvalMessage);
                _ = ObservePendingApprovalAsync(approvalMessage);

                return;
            }

            Messages.Add(approvalMessage);
            _activeApprovalMessage = approvalMessage.IsPending ? approvalMessage : null;
            SetActiveRunAssistantMessage(null);
            _ = ObservePendingApprovalAsync(approvalMessage);
        }

        private void UpdateExistingApproval(ToolApprovalMessageViewModel existing, ToolApprovalMessageViewModel approvalMessage)
        {
            ApplyKnownApprovalSubmission(existing);
            existing.CheckMailPreview(approvalMessage.Approval);

            if (!approvalMessage.IsPending)
                existing.MarkDecisionRecorded(approvalMessage.Approval.Status);

            _activeApprovalMessage = existing.IsPending ? existing : null;
            _ = ObservePendingApprovalAsync(existing);
        }

        private static bool IsEmptyAssistantMessage(ChatMessageViewModel message)
        {
            return !message.IsUser && message is not ToolApprovalMessageViewModel && message.Content.Count == 0 && message.IsAwaitingResponse;
        }

        private async Task ProcessToolApprovalDecisionAsync(ToolApprovalMessageViewModel approvalMessage, string decision)
        {
            var contextVersion = _approvalContextVersion;
            var cancellationToken = _approvalContextCts.Token;

            if (!IsCurrentApproval(approvalMessage, contextVersion))
                return;

            try
            {
                RenderTimings?.Decision(approvalMessage.RunId, approvalMessage.Approval.ApprovalRequestId);
                if (string.Equals(decision, ApproveDecision, StringComparison.Ordinal))
                {
                    await _runService.ApproveRunApprovalAsync(approvalMessage.RunId, approvalMessage.Approval.ApprovalRequestId, cancellationToken);
                }
                else
                {
                    await _runService.RejectRunApprovalAsync(approvalMessage.RunId, approvalMessage.Approval.ApprovalRequestId, cancellationToken);
                }
            }
            catch (Exception ex)
            {
                RenderTimings?.DiscardDecision(approvalMessage.RunId, approvalMessage.Approval.ApprovalRequestId);
                _loggerService.Error(ex, "Run approval submission was not acknowledged.");

                if (IsCurrentApproval(approvalMessage, contextVersion))
                    await RecoverApprovalDecisionAsync(approvalMessage);

                return;
            }

            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (IsCurrentApproval(approvalMessage, contextVersion))
                {
                    approvalMessage.MarkDecisionRecorded(decision == ApproveDecision ? "approved" : "rejected");
                    ApplyAcknowledgedToolStatus(approvalMessage);
                }
            });

            if (IsCurrentApproval(approvalMessage, contextVersion))
                await ContinueAcknowledgedApprovalAsync(approvalMessage, contextVersion, cancellationToken);
        }

        // Legacy voice calls can name a single tool without supplying a gated call list.
        private static bool CanApproveInline(MessageContentItem? item)
        {
            static bool RequiresReview(string? tool) => ToolApprovalEnvelopePolicy.IsDeskPreparation(tool)
                || tool != null && MailTrackingReview.Supports(tool);

            return !RequiresReview(item?.FunctionName) && item?.PendingApproval?.GatedToolCalls?
                .Any(call => RequiresReview(call?.ToolName)) != true;
        }

        private async Task ProcessInlineRealtimeToolApprovalDecisionAsync(MessageContentItem? contentItem, string decision)
        {
            if (decision == ApproveDecision && !CanApproveInline(contentItem))
                return;

            var contextVersion = _approvalContextVersion;
            var session = _realtimeVoiceSession;
            var approvalRequestId = contentItem?.PendingApproval?.ApprovalRequestId;

            if (string.IsNullOrWhiteSpace(approvalRequestId) || _isDisposed || !IsActiveViewModel || contentItem?.HasPendingApprovalPending != true || !Messages.Any(message => message.Content.Contains(contentItem)))
            {
                return;
            }

            try
            {
                if (session == null || !session.IsOpen)
                {
                    throw new InvalidOperationException("Realtime voice session is not connected.");
                }

                await session.SendToolApprovalDecisionAsync(approvalRequestId, decision, _realtimeVoiceCts?.Token ?? CancellationToken.None);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to process realtime tool approval decision.");

                if (contextVersion != _approvalContextVersion || !ReferenceEquals(session, _realtimeVoiceSession))
                    return;

                _inAppNotificationService.Display($"Failed to {decision} tool approval: {ex.Message}");
            }
        }

        public async Task<List<ChatMessageDto>> MapMessagesToApiMessagesAsync()
        {
            IEnumerable<Task<ChatMessageDto>> tasks = Messages.Where(message => message is not ToolApprovalMessageViewModel && !message.IsTransientRunMessage).Select(async message =>
            {
                var messageDto = _chatMessageViewModelMapper.MapToDto(message);

                return messageDto;
            });
            // In the case of GAIA, backend will determine whether or not to exclude images from the
            // passed messages, so we can pass all messages to the backend
            var apiMessages = await Task.WhenAll(tasks);

            return apiMessages.ToList();
        }

        private async Task UpdateErrorMessageAsync(string message, string errorMessage)
        {
            _loggerService.Error(errorMessage);
            await PresentRunFailureAsync(new RunFailureDto { Message = message, Code = "ai_execution_failed", Retryable = false, });
        }

        private Task PresentRunPauseAsync(RunPauseDto pause)
        {
            var contextVersion = _approvalContextVersion;
            var conversationId = CurrentConversation.Id;
            return _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (IsCurrentResponse(contextVersion, conversationId)) PresentRunPause(pause);
            });
        }

        private void PresentRunPause(RunPauseDto pause)
        {
            _pausedRun = pause;
            _currentRunId = pause.RunId;
            RunPauseMessage = $"{pause.Title}. {pause.Message}";
            if (_activeRunAssistantMessage != null)
            {
                _activeRunAssistantMessage.IsAwaitingResponse = false;
                _activeRunAssistantMessage.IsStreamingText = false;
                if (IsEmptyAssistantMessage(_activeRunAssistantMessage)) Messages.Remove(_activeRunAssistantMessage);
                else _activeRunAssistantMessage.IsIncomplete = true;
            }
            IsTyping = false;
        }

        private Task PresentRunFailureAsync(RunFailureDto failure)
        {
            var contextVersion = _approvalContextVersion;
            var conversationId = CurrentConversation.Id;
            return _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (IsCurrentResponse(contextVersion, conversationId)) PresentRunFailure(failure);
            });
        }

        private void PresentRunFailure(RunFailureDto failure)
        {
            _loggerService.Error($"GAIA run failed with code '{failure.Code}'.");
            if (_activeRunAssistantMessage != null && Messages.Contains(_activeRunAssistantMessage))
            {
                if (IsEmptyAssistantMessage(_activeRunAssistantMessage))
                {
                    Messages.Remove(_activeRunAssistantMessage);
                }
                else
                {
                    _activeRunAssistantMessage.IsIncomplete = true;
                }
            }

            var errorDto = new ChatErrorMessageDto
            {
                Role = "system",
                Content = new List<MessageContentItem>(),
                ErrorMessage = failure.Message,
                ErrorCode = failure.Code,
                ErrorRetryable = failure.Retryable,
                RunId = failure.RunId,
                ConversationId = CurrentConversation.Id ?? string.Empty,
            };
            var errorMessageViewModel = _chatMessageViewModelFactory.CreateViewModel<ChatMessageViewModel>(errorDto);
            Messages.Add(errorMessageViewModel);
            newMessageIndex = Messages.IndexOf(errorMessageViewModel);
            SetActiveRunAssistantMessage(null);
        }

        private string GetCurrentAssistantText()
        {
            if (newMessageIndex < 0 || newMessageIndex >= Messages.Count)
            {
                return string.Empty;
            }

            return string.Join(string.Empty, Messages[newMessageIndex].Content.Where(content => content.Type == "text" && !string.IsNullOrWhiteSpace(content.Text)).Select(content => content.Text));
        }

        private ChatMessageViewModel UpsertRealtimeUserTranscript(string text, RealtimeTimelineMetadata metadata)
        {
            var userMessage = FindRealtimeMessage(metadata, "user");

            if (userMessage == null)
            {
                userMessage = _chatMessageViewModelFactory.CreateViewModelFromDto(new ChatMessageDto { Role = "user", ConversationId = CurrentConversation?.Id ?? string.Empty, Content = new List<MessageContentItem>() });
                ApplyRealtimeMetadata(userMessage, metadata);
                InsertRealtimeMessage(userMessage, metadata);
            }

            ApplyRealtimeMetadata(userMessage, metadata);
            userMessage.Role = "user";
            userMessage.ConversationId = CurrentConversation?.Id ?? userMessage.ConversationId;

            var content = userMessage.Content ?? new ObservableCollection<MessageContentItem>();
            userMessage.Content = content;

            var item = content.FirstOrDefault(existingItem => existingItem.Type == "text" && (string.IsNullOrEmpty(metadata.ContentItemId) || existingItem.ContentItemId == metadata.ContentItemId));

            if (item != null)
            {
                item.ContentItemId = metadata.ContentItemId ?? item.ContentItemId;
                item.Text = text;
            }
            else
            {
                content.Add(new MessageContentItem { Type = "text", ContentItemId = metadata.ContentItemId, Text = text, });
            }

            return userMessage;
        }

        private ChatMessageViewModel? FindRealtimeMessage(RealtimeTimelineMetadata? metadata, string? role = null)
        {
            if (metadata == null)
            {
                return null;
            }

            bool RoleMatches(ChatMessageViewModel message) => string.IsNullOrWhiteSpace(role) || (message is not ToolApprovalMessageViewModel && string.Equals(message.Role, role, StringComparison.Ordinal));

            if (!string.IsNullOrWhiteSpace(metadata.EntryId))
            {
                var byEntryId = Messages.FirstOrDefault(message => RoleMatches(message) && string.Equals(message.RealtimeEntryId, metadata.EntryId, StringComparison.Ordinal));

                return byEntryId;
            }

            if (!string.IsNullOrWhiteSpace(metadata.TimelineItemId))
            {
                var byTimelineItemId = Messages.FirstOrDefault(message => RoleMatches(message) && string.Equals(message.RealtimeTimelineItemId, metadata.TimelineItemId, StringComparison.Ordinal));

                if (byTimelineItemId != null)
                {
                    return byTimelineItemId;
                }
            }

            return null;
        }

        private int FindRealtimeInsertionIndex(RealtimeTimelineMetadata metadata)
        {
            if (!metadata.HasPlacement)
            {
                return -1;
            }

            if (!string.IsNullOrWhiteSpace(metadata.PreviousEntryId)
                && RealtimeIndexOf(message => message.RealtimeEntryId == metadata.PreviousEntryId) is int previous)
            {
                return previous + 1;
            }

            if (metadata.EntryIndex is int entry
                && RealtimeIndexOf(message => message.RealtimeSessionId == metadata.SessionId && message.RealtimeEntryIndex > entry) is int next)
            {
                return next;
            }

            if (metadata.HasTimeline && FindTimelineAnchor(metadata) is int anchor)
            {
                return anchor;
            }

            return metadata.ReceivedSequence is int sequence
                ? RealtimeIndexOf(message => message.RealtimeSessionId == metadata.SessionId && message.RealtimeReceivedSequence > sequence) ?? -1
                : -1;
        }

        private int? FindTimelineAnchor(RealtimeTimelineMetadata metadata)
        {
            var child = RealtimeIndexOf(message => message.RealtimePreviousItemId == metadata.TimelineItemId);
            if (child.HasValue || string.IsNullOrWhiteSpace(metadata.PreviousItemId))
            {
                return child;
            }

            return RealtimeIndexOf(message => message.RealtimeTimelineItemId == metadata.PreviousItemId) + 1;
        }

        private int? RealtimeIndexOf(Predicate<ChatMessageViewModel> matches)
        {
            for (var index = 0; index < Messages.Count; index++)
            {
                if (matches(Messages[index]))
                {
                    return index;
                }
            }

            return null;
        }

        private void InsertRealtimeMessage(ChatMessageViewModel message, RealtimeTimelineMetadata metadata)
        {
            var insertionIndex = FindRealtimeInsertionIndex(metadata);

            if (insertionIndex >= 0)
            {
                Messages.Insert(insertionIndex, message);

                return;
            }

            Messages.Add(message);
        }

        private static void ApplyRealtimeMetadata(ChatMessageViewModel message, RealtimeTimelineMetadata? metadata)
        {
            if (metadata == null)
            {
                return;
            }

            message.RealtimeSessionId = metadata.SessionId ?? message.RealtimeSessionId;
            message.RealtimeTurnId = metadata.TurnId ?? message.RealtimeTurnId;
            message.RealtimeEntryId = metadata.EntryId ?? message.RealtimeEntryId;
            message.RealtimeEntryRole = metadata.EntryRole ?? message.RealtimeEntryRole;
            message.RealtimeEntryStatus = metadata.EntryStatus ?? message.RealtimeEntryStatus;
            message.RealtimeEntryIndex = metadata.EntryIndex ?? message.RealtimeEntryIndex;
            message.RealtimePreviousEntryId = metadata.PreviousEntryId ?? message.RealtimePreviousEntryId;
            message.RealtimeTimelineItemId = metadata.TimelineItemId ?? message.RealtimeTimelineItemId;
            message.RealtimePreviousItemId = metadata.PreviousItemId ?? message.RealtimePreviousItemId;
            message.RealtimeContentItemId = metadata.ContentItemId ?? message.RealtimeContentItemId;
            message.RealtimeReceivedSequence = metadata.ReceivedSequence ?? message.RealtimeReceivedSequence;
        }

        private static RealtimeTimelineMetadata GetRealtimeTimelineMetadata(JsonElement jsonData)
        {
            var source = jsonData;

            if (!jsonData.TryGetProperty("timelineItemId", out _) && jsonData.TryGetProperty("item", out var itemProperty) && itemProperty.ValueKind == JsonValueKind.Object)
            {
                source = itemProperty;
            }

            return new RealtimeTimelineMetadata
            {
                SessionId = TryGetStringProperty(source, "sessionId") ?? TryGetStringProperty(jsonData, "sessionId"),
                TurnId = TryGetStringProperty(source, "turnId") ?? TryGetStringProperty(jsonData, "turnId"),
                EntryId = TryGetStringProperty(source, "entryId") ?? TryGetStringProperty(jsonData, "entryId"),
                EntryRole = TryGetStringProperty(source, "entryRole") ?? TryGetStringProperty(jsonData, "entryRole"),
                EntryStatus = TryGetStringProperty(source, "entryStatus") ?? TryGetStringProperty(jsonData, "entryStatus"),
                EntryIndex = TryGetIntProperty(source, "entryIndex") ?? TryGetIntProperty(jsonData, "entryIndex"),
                PreviousEntryId = TryGetStringProperty(source, "previousEntryId") ?? TryGetStringProperty(jsonData, "previousEntryId"),
                TimelineItemId = TryGetStringProperty(source, "timelineItemId") ?? TryGetStringProperty(jsonData, "timelineItemId") ?? TryGetStringProperty(jsonData, "firstTimelineItemId") ?? TryGetStringProperty(source, "id"),
                PreviousItemId = TryGetStringProperty(source, "previousItemId") ?? TryGetStringProperty(jsonData, "previousItemId"),
                ContentItemId = TryGetStringProperty(source, "contentItemId"),
                ReceivedSequence = TryGetIntProperty(source, "receivedSequence") ?? TryGetIntProperty(jsonData, "receivedSequence"),
            };
        }

        private static string? GetRealtimeEntryRole(JsonElement jsonData, RealtimeTimelineMetadata metadata)
        {
            if (!string.IsNullOrWhiteSpace(metadata.EntryRole))
            {
                return metadata.EntryRole;
            }

            if (jsonData.TryGetProperty("item", out var itemProperty) && itemProperty.ValueKind == JsonValueKind.Object)
            {
                return TryGetStringProperty(itemProperty, "role");
            }

            return TryGetStringProperty(jsonData, "role");
        }

        private static string? TryGetRealtimeEntryText(JsonElement jsonData)
        {
            if (!jsonData.TryGetProperty("item", out var itemProperty) || itemProperty.ValueKind != JsonValueKind.Object || !itemProperty.TryGetProperty("content", out var contentProperty) || contentProperty.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var textParts = new List<string>();

            foreach (var contentItem in contentProperty.EnumerateArray())
            {
                var type = TryGetStringProperty(contentItem, "type");

                if (type is not ("text" or "input_text" or "output_text"))
                {
                    continue;
                }

                var text = TryGetStringProperty(contentItem, "text");

                if (!string.IsNullOrWhiteSpace(text))
                {
                    textParts.Add(text);
                }
            }

            return textParts.Count == 0 ? null : string.Join(string.Empty, textParts);
        }

        private static string? TryGetRealtimeContentItemText(JsonElement jsonData)
        {
            if (jsonData.TryGetProperty("text", out var textProperty) && textProperty.ValueKind == JsonValueKind.String)
            {
                return textProperty.GetString();
            }

            if (jsonData.TryGetProperty("contentItem", out var contentItemProperty) && contentItemProperty.ValueKind == JsonValueKind.Object && contentItemProperty.TryGetProperty("text", out var contentItemTextProperty) && contentItemTextProperty.ValueKind == JsonValueKind.String)
            {
                return contentItemTextProperty.GetString();
            }

            return null;
        }

        private void ApplyAssistantContentDelta(
            string contentType,
            string delta,
            string? contentItemId = null,
            bool replace = false,
            RealtimeTimelineMetadata? metadata = null)
        {
            var assistantMessage = EnsureActiveRunAssistantMessage(metadata);
            ApplyRealtimeMetadata(assistantMessage, metadata);
            if (contentType == "text")
                assistantMessage.IsStreamingText = true;

            MarkAssistantResponseVisible(assistantMessage, contentType, delta);

            var content = assistantMessage.Content ?? new ObservableCollection<MessageContentItem>();
            assistantMessage.Content = content;

            var lastItem = content.LastOrDefault(item => string.Equals(item.Type, contentType, StringComparison.Ordinal) && (!string.Equals(contentType, ReasoningTextType, StringComparison.Ordinal) || !item.IsComplete) && (string.IsNullOrEmpty(contentItemId) || string.Equals(item.ContentItemId, contentItemId, StringComparison.Ordinal)));

            if (lastItem != null)
            {
                lastItem.ContentItemId = contentItemId ?? lastItem.ContentItemId;
                lastItem.Text = replace ? delta : lastItem.Text + delta;

                return;
            }

            content.Add(new MessageContentItem { Type = contentType, ContentItemId = contentItemId, Text = delta });
        }

        private void SetAssistantContentText(
            string contentType,
            string text,
            string? contentItemId = null,
            RealtimeTimelineMetadata? metadata = null)
        {
            var assistantMessage = EnsureActiveRunAssistantMessage(metadata);
            ApplyRealtimeMetadata(assistantMessage, metadata);
            if (contentType == "text")
                assistantMessage.IsStreamingText = false;

            MarkAssistantResponseVisible(assistantMessage, contentType, text);

            var content = assistantMessage.Content ?? new ObservableCollection<MessageContentItem>();
            assistantMessage.Content = content;

            var item = content.LastOrDefault(existingItem => string.Equals(existingItem.Type, contentType, StringComparison.Ordinal) && (string.IsNullOrEmpty(contentItemId) || string.Equals(existingItem.ContentItemId, contentItemId, StringComparison.Ordinal)));

            if (item != null)
            {
                item.ContentItemId = contentItemId ?? item.ContentItemId;
                item.Text = text;

                return;
            }

            content.Add(new MessageContentItem { Type = contentType, ContentItemId = contentItemId, Text = text });
        }

        private void ReplaceAssistantContent(IReadOnlyCollection<MessageContentItem> contentItems, string? runId = null, int? sequence = null)
        {
            var reconciled = new List<MessageContentItem>();

            foreach (var item in contentItems)
            {
                var duplicate = reconciled.FirstOrDefault(candidate => _toolInvocations.Matches(candidate, item, runId));

                if (duplicate != null)
                {
                    _toolInvocations.Merge(duplicate, item, runId, sequence);
                    RememberApprovalToolState(item, runId, sequence, authoritative: true);
                    continue;
                }

                var original = FindOriginalToolInvocation(item, runId, null);

                if (original.HasValue)
                {
                    _toolInvocations.Merge(original.Value.Item, item, runId, sequence);
                    RememberApprovalToolState(item, runId, sequence, authoritative: true);

                    if (ReferenceEquals(original.Value.Message, _activeRunAssistantMessage))
                        reconciled.Add(original.Value.Item);
                }
                else
                {
                    _toolInvocations.Track(item, runId, sequence);
                    RememberApprovalToolState(item, runId, sequence, authoritative: true);
                    reconciled.Add(item);
                }
            }

            if (reconciled.Count == 0)
                return;

            var assistantMessage = EnsureActiveRunAssistantMessage();

            foreach (var item in assistantMessage.Content.Where(item => item.Type == ToolInvocationType && !reconciled.Contains(item)))
            {
                reconciled.Insert(Math.Min(assistantMessage.Content.IndexOf(item), reconciled.Count), item);
            }

            assistantMessage.IsStreamingText = false;
            MarkAssistantResponseVisible(assistantMessage, reconciled);
            assistantMessage.Content = new ObservableCollection<MessageContentItem>(reconciled);
        }

        private void CompleteAssistantReasoningItem(string text, string? contentItemId = null)
        {
            var assistantMessage = EnsureActiveRunAssistantMessage();
            MarkAssistantResponseVisible(assistantMessage, ReasoningTextType, text);

            var content = assistantMessage.Content ?? new ObservableCollection<MessageContentItem>();
            assistantMessage.Content = content;

            var pendingReasoningItem = content.LastOrDefault(item => string.Equals(item.Type, ReasoningTextType, StringComparison.Ordinal) && !item.IsComplete && (string.IsNullOrEmpty(contentItemId) || string.Equals(item.ContentItemId, contentItemId, StringComparison.Ordinal)));

            if (pendingReasoningItem != null)
            {
                pendingReasoningItem.ContentItemId = contentItemId ?? pendingReasoningItem.ContentItemId;
                pendingReasoningItem.Text = text;
                pendingReasoningItem.IsComplete = true;

                return;
            }

            if (content.Any(item => string.Equals(item.Type, ReasoningTextType, StringComparison.Ordinal) && (string.IsNullOrEmpty(contentItemId) || string.Equals(item.ContentItemId, contentItemId, StringComparison.Ordinal)) && string.Equals(item.Text, text, StringComparison.Ordinal)))
            {
                return;
            }

            var finalTextItem = content.FirstOrDefault(item => string.Equals(item.Type, "text", StringComparison.Ordinal));
            var completedReasoningItem = new MessageContentItem
            {
                Type = ReasoningTextType,
                ContentItemId = contentItemId,
                Text = text,
                IsComplete = true,
            };

            if (finalTextItem != null)
            {
                content.Insert(content.IndexOf(finalTextItem), completedReasoningItem);

                return;
            }

            content.Add(completedReasoningItem);
        }

        private void UpsertAssistantContentItem(
            MessageContentItem contentItem,
            RealtimeTimelineMetadata? metadata = null,
            string? runId = null,
            int? sequence = null)
        {
            var original = FindOriginalToolInvocation(contentItem, runId, metadata?.SessionId);

            if (original.HasValue)
            {
                _toolInvocations.Merge(original.Value.Item, contentItem, runId, sequence ?? metadata?.ReceivedSequence);
                RememberApprovalToolState(contentItem, runId, sequence, authoritative: metadata == null);

                return;
            }

            _toolInvocations.Track(contentItem, runId, sequence ?? metadata?.ReceivedSequence);
            RememberApprovalToolState(contentItem, runId, sequence, authoritative: metadata == null);

            var assistantMessage = EnsureActiveRunAssistantMessage(metadata);
            ApplyRealtimeMetadata(assistantMessage, metadata);
            MarkAssistantResponseVisible(assistantMessage, [contentItem]);

            var content = assistantMessage.Content ?? new ObservableCollection<MessageContentItem>();
            assistantMessage.Content = content;

            var existingItem = contentItem.Type == ToolInvocationType ? null : content.FirstOrDefault(item => !string.IsNullOrEmpty(contentItem.ContentItemId) && string.Equals(item.Type, contentItem.Type, StringComparison.Ordinal) && string.Equals(item.ContentItemId, contentItem.ContentItemId, StringComparison.Ordinal));

            if (existingItem != null)
            {
                var existingIndex = content.IndexOf(existingItem);
                content[existingIndex] = contentItem;

                return;
            }

            if (metadata?.HasPlacement == true)
            {
                content.Add(contentItem);

                return;
            }

            var finalTextItem = content.FirstOrDefault(item => string.Equals(item.Type, "text", StringComparison.Ordinal));

            if (finalTextItem != null)
            {
                content.Insert(content.IndexOf(finalTextItem), contentItem);

                return;
            }

            content.Add(contentItem);
        }

        private static void MarkAssistantResponseVisible(ChatMessageViewModel assistantMessage, string contentType, string? text)
        {
            if (contentType is "text" or ReasoningTextType or IntermediateTextType && !string.IsNullOrWhiteSpace(text))
            {
                assistantMessage.IsAwaitingResponse = false;
            }
        }

        private static void MarkAssistantResponseVisible(ChatMessageViewModel assistantMessage, IEnumerable<MessageContentItem> contentItems)
        {
            if (contentItems.Any(IsVisibleAssistantContent))
            {
                assistantMessage.IsAwaitingResponse = false;
            }
        }

        private static bool IsVisibleAssistantContent(MessageContentItem contentItem)
        {
            if (contentItem.Type is "text" or ReasoningTextType or IntermediateTextType)
            {
                return !string.IsNullOrWhiteSpace(contentItem.Text);
            }

            if (contentItem.Type == ToolInvocationType)
            {
                return !IsHiddenRealtimeToolInvocation(contentItem);
            }

            return contentItem.Type is ImageType or "audio" or "video" or "document" or "file" && (!string.IsNullOrWhiteSpace(contentItem.Url) || !string.IsNullOrWhiteSpace(contentItem.MediaId) || !string.IsNullOrWhiteSpace(contentItem.FileName));
        }

        private static bool IsHiddenRealtimeToolInvocation(MessageContentItem contentItem)
        {
            if (!string.Equals(contentItem.Type, ToolInvocationType, StringComparison.Ordinal))
            {
                return false;
            }

            return string.Equals(contentItem.FunctionName, "submit_tool_approval_decision", StringComparison.Ordinal) || string.Equals(contentItem.ToolId, "submit_tool_approval_decision", StringComparison.Ordinal);
        }

        private ChatMessageViewModel EnsureActiveRunAssistantMessage(RealtimeTimelineMetadata? metadata = null)
        {
            var realtimeMessage = FindRealtimeMessage(metadata, AssistantRole);

            if (realtimeMessage != null)
            {
                SetActiveRunAssistantMessage(realtimeMessage);
                newMessageIndex = Messages.IndexOf(realtimeMessage);

                return realtimeMessage;
            }

            if (_activeRunAssistantMessage != null && Messages.Contains(_activeRunAssistantMessage))
            {
                if (metadata?.HasPlacement == true && !string.Equals(_activeRunAssistantMessage.RealtimeEntryId, metadata.EntryId, StringComparison.Ordinal))
                {
                    var assistantMessageForEntry = CreateTemporaryAssistantMessage();
                    ApplyRealtimeMetadata(assistantMessageForEntry, metadata);
                    InsertRealtimeMessage(assistantMessageForEntry, metadata);
                    SetActiveRunAssistantMessage(assistantMessageForEntry);
                    newMessageIndex = Messages.IndexOf(assistantMessageForEntry);

                    return assistantMessageForEntry;
                }

                _activeRunAssistantMessage.SourceRunId ??= _currentRunId;
                newMessageIndex = Messages.IndexOf(_activeRunAssistantMessage);
                ApplyRealtimeMetadata(_activeRunAssistantMessage, metadata);

                return _activeRunAssistantMessage;
            }

            var assistantMessage = CreateTemporaryAssistantMessage();
            if (metadata == null) assistantMessage.SourceRunId = _currentRunId;
            ApplyRealtimeMetadata(assistantMessage, metadata);

            if (metadata?.HasPlacement == true)
            {
                InsertRealtimeMessage(assistantMessage, metadata);
            }
            else
            {
                Messages.Add(assistantMessage);
            }

            SetActiveRunAssistantMessage(assistantMessage);
            newMessageIndex = Messages.IndexOf(assistantMessage);

            return assistantMessage;
        }

        private void SetActiveRunAssistantMessage(ChatMessageViewModel? message)
        {
            if (_activeRunAssistantMessage == message)
                return;

            if (_activeRunAssistantMessage != null)
                _activeRunAssistantMessage.IsStreamingText = false;

            _activeRunAssistantMessage = message;
            UpdateCompanionAnchor();
        }

        private void RemoveActiveRunAssistantMessage()
        {
            if (_activeRunAssistantMessage == null)
            {
                return;
            }

            var index = Messages.IndexOf(_activeRunAssistantMessage);

            if (index >= 0)
            {
                Messages.RemoveAt(index);

                if (newMessageIndex >= Messages.Count)
                {
                    newMessageIndex = Messages.Count - 1;
                }
            }

            SetActiveRunAssistantMessage(null);
        }

        private void RemoveActiveApprovalMessage()
        {
            if (_activeApprovalMessage == null)
            {
                return;
            }

            Messages.Remove(_activeApprovalMessage);
            _activeApprovalMessage = null;
        }

        private void RemoveTransientRunUi()
        {
            RemoveActiveApprovalMessage();
            RemoveActiveRunAssistantMessage();
        }

        private void MarkActiveRunAssistantMessageComplete(string? resumedRun = null)
        {
            if (resumedRun != null)
                _ = AttachSavedAnswersAsync(Messages.Where(row => row.SourceRunId == resumedRun));
            else if (_activeRunAssistantMessage is { Answers.Count: > 0 } answer)
                _ = AttachSavedAnswersAsync([answer]);

            if (_activeRunAssistantMessage != null && Messages.Contains(_activeRunAssistantMessage))
            {
                _activeRunAssistantMessage.IsAwaitingResponse = false;
                _activeRunAssistantMessage.IsTransientRunMessage = false;
                RenderTimings?.Complete(resumedRun ?? _activeRunAssistantMessage.SourceRunId, _activeRunAssistantMessage);
                newMessageIndex = Messages.IndexOf(_activeRunAssistantMessage);
            }

            SetActiveRunAssistantMessage(null);
            _activeApprovalMessage = null;
        }

        private ChatMessageViewModel CreateNewUserMessage(string message, List<string>? imageUris = null)
        {
            ChatMessageDto dto;

            if (imageUris != null && imageUris.Count > 0)
            {
                var imageContentItems = imageUris.Select(uri => new MessageContentItem
                {
                    Type = ChatMediaAttachment.Kind(uri),
                    FileName = Uri.UnescapeDataString(System.IO.Path.GetFileName(uri)),
                    Url = uri,
                    FileSize = _draftFiles.GetValueOrDefault(uri).VideoBytes ?? _draftFiles.GetValueOrDefault(uri).AudioBytes,
                }).ToList();
                var content = new List<MessageContentItem>
                {
                    new MessageContentItem
                    {
                        Type = "text",
                        Text = message
                    },
                };
                content.AddRange(imageContentItems);
                dto = new ChatMessageDto
                {
                    Role = "user",
                    Content = content,
                    ConversationId = CurrentConversation.Id ?? string.Empty,
                };
            }
            else
            {
                dto = new ChatMessageDto
                {
                    Role = "user",
                    Content = new List<MessageContentItem>
                    {
                        new MessageContentItem
                        {
                            Type = "text",
                            Text = message
                        }
                    },
                    ConversationId = CurrentConversation.Id ?? string.Empty
                };
            }

            return _chatMessageViewModelFactory.CreateViewModelFromDto(dto);
        }

        private ChatMessageViewModel CreateTemporaryAssistantMessage()
        {
            var messageViewModel = _chatMessageViewModelFactory.CreateViewModelFromDto(new ChatMessageDto { Role = AssistantRole, Content = new List<MessageContentItem>(), ConversationId = CurrentConversation.Id ?? string.Empty });
            messageViewModel.SourceRunId = _currentRunId;
            messageViewModel.IsTransientRunMessage = true;
            messageViewModel.IsAwaitingResponse = true;

            return messageViewModel;
        }

        public async Task ExportChatToFile()
        {
            var msgs = Messages.Select(m => _chatMessageViewModelMapper.MapToDto(m)).ToList();
            await _chatFileService.SaveMessagesToFileAsync($"messages-export.txt", msgs);
        }

        private async Task ReadMessageAloudAsync(ChatMessageViewModel? message)
        {
            if (message == null || !message.CanReadAloud)
            {
                return;
            }

            await _messageReadAloudService.ReadAloudAsync(message);
        }

        private void StopReadAloud(ChatMessageViewModel? message)
        {
            _messageReadAloudService.Stop(message);
        }

        private void Messages_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            SynchronizeTimelineMessages();
            NotifyHistoryVideoChanged();

            if (e.NewItems != null)
            {
                ConfigureMessageActions(e.NewItems.OfType<ChatMessageViewModel>());
            }
        }

        private void ConfigureMessageActions(IEnumerable<ChatMessageViewModel> messages)
        {
            foreach (var message in messages)
            {
                message.ConfigureMessageActions(CopyMessage, CopyMessageToPrompt, ReadMessageAloudAsync, StopReadAloud);
                message.ConfigureVoiceHistory(OpenVoiceHistoryAsync);
            }
        }

        public void CopyMessage(ChatMessageViewModel? message)
        {
            if (message == null)
            {
                return;
            }

            var messageDto = _chatMessageViewModelMapper.MapToDto(message);
            _windowsService.CopyToClipboard(messageDto);
        }

        private async Task AttachFilesAsync(string kind)
        {
            var conversation = CurrentConversation;

            try
            {
                var limits = InputLimits;
                var replacePhotos = kind == ImageType && limits == null;
                var existingKinds = AttachedImages.Where(path => !replacePhotos || IsClip(path))
                    .Select(ChatMediaAttachment.Kind)
                    .Concat(Enumerable.Repeat(ImageType, SavedImageReferences.Count))
                    .ToArray();
                var files = await _imageFileService.ChooseChatFilesAsync(kind, limits, existingKinds);
                var imagesToAttach = files.ToList();

                if (_isDisposed || !ReferenceEquals(conversation, CurrentConversation) || imagesToAttach.Count == 0)
                    return;

                if (!await AddDraftFilesAsync(imagesToAttach, replacePhotos)) return;
                if (MediaIssue == null)
                    _inAppNotificationService.Display(imagesToAttach.Count == 1 ? "File attached." : $"Attached {imagesToAttach.Count} files.");
            }
            catch (Exception exception)
            {
                _loggerService.Warn($"Attachment picker unavailable: {exception.GetType().Name}");

                if (!_isDisposed && ReferenceEquals(conversation, CurrentConversation))
                    _inAppNotificationService.Display(exception is InvalidOperationException ? exception.Message : "Could not open the file picker.");
            }
        }

        public async Task<bool> AddDraftFilesAsync(IReadOnlyList<string> paths, bool replacePhotos = false)
        {
            var conversation = CurrentConversation;
            var previous = AttachedImages.ToArray();
            var next = (replacePhotos ? previous.Where(IsClip) : previous).Concat(paths).ToList();
            var savedCount = SavedImageReferences.Count;
            var limits = InputLimits;
            var countIssue = ChatMediaAttachment.CountIssue(limits, next.Select(ChatMediaAttachment.Kind), savedCount);
            if (countIssue != null) throw new InvalidOperationException(countIssue);

            var details = new Dictionary<string, ChatFileDetails>();
            foreach (var path in next.Distinct())
            {
                details[path] = _draftFiles.TryGetValue(path, out var cached)
                    ? cached
                    : await _imageFileService.GetChatFileDetailsAsync(path);
            }

            if (_isDisposed || !ReferenceEquals(conversation, CurrentConversation)
                || savedCount != SavedImageReferences.Count || !previous.SequenceEqual(AttachedImages)) return false;

            if (ChatMediaAttachment.InlineBudget(limits, next.Any(IsClip)) is int budget
                && ChatMediaAttachment.FileIssue(limits, budget, next.Select(path => details[path])) is { } sizeIssue)
                throw new InvalidOperationException(sizeIssue);

            _draftFiles = details;
            AttachedImages = new ObservableCollection<string>(next);
            return true;
        }

        private async Task AttachImageFromClipboard()
        {
            var conversation = CurrentConversation;
            try
            {
                var imageBuffer = await _windowsService.GetImageFromClipboardAsPngAsync();
                if (imageBuffer == null || _isDisposed || !ReferenceEquals(conversation, CurrentConversation))
                    return;

                var path = await _imageFileService.SaveImageToTemporaryAsync(imageBuffer);
                if (!_isDisposed && ReferenceEquals(conversation, CurrentConversation))
                    await AddDraftFilesAsync([path]);
            }
            catch (Exception ex)
            {
                if (!_isDisposed && ReferenceEquals(conversation, CurrentConversation))
                    _inAppNotificationService.Display(ex is InvalidOperationException ? ex.Message : "Could not attach the clipboard image. Try copying it again.");
            }
        }

        private void OnChatUpdated(object? sender, ChatUpdatedEvent e)
        {
            if (e.Conversation.Fresh is bool fresh && e.Conversation.Id != CurrentConversation?.Id)
                UpdateSourcePrivacy(e.Conversation.Id, fresh, e.Conversation.SummaryVersion);

            if (CurrentConversation != null && CurrentConversation.Id == e.Conversation.Id)
            {
                if (CurrentConversation.SummaryVersion > e.Conversation.SummaryVersion)
                    return;

                if ((e.Conversation.FreshChanged || e.Conversation.WorkUpdatesChanged ||
                    (e.Conversation.Fresh.HasValue && e.Conversation.Fresh != CurrentConversation.Fresh) ||
                    (e.Conversation.WorkUpdates != null && e.Conversation.WorkUpdates != CurrentConversation.WorkUpdates)) &&
                    _realtimeVoiceCts != null && !voiceEnding)
                {
                    voiceCallCoordinator?.CancelInsightOffer();
                    _ = CloseRealtimeVoiceSessionAsync("Chat privacy changed. Reconnect to use the new settings.");
                }

                CurrentConversation.UpdateFromDto(e.Conversation);
                OnPropertyChanged(nameof(CurrentConversation));
                OnPropertyChanged(nameof(CanDelegateInActivity));
                NotifyModelInputChanged();

                if (CurrentConversation.Fresh == true)
                    ForgetSources();

                ObserveSummary();
            }
        }

        private async Task MarkConversationReadIfNeededAsync(long readThroughSequence)
        {
            var conversationId = CurrentConversation?.Id;

            if (!IsActiveViewModel || IsDetachedForCompanion || string.IsNullOrWhiteSpace(conversationId) || CurrentConversation?.HasUnread != true)
            {
                return;
            }

            var owner = CurrentConversation;
            var contextVersion = _approvalContextVersion;

            if (_acknowledgedReadSequences.TryGetValue(conversationId, out var acknowledgedSequence) && acknowledgedSequence >= readThroughSequence)
            {
                return;
            }

            if (_inflightReadSequences.TryGetValue(conversationId, out var inflightSequence) && inflightSequence >= readThroughSequence)
            {
                return;
            }

            _inflightReadSequences[conversationId] = readThroughSequence;

            try
            {
                if (await _conversationService.MarkConversationReadAsync(conversationId, readThroughSequence) is not long confirmed ||
                    _isDisposed || contextVersion != _approvalContextVersion || !ReferenceEquals(owner, CurrentConversation))
                    return;

                _acknowledgedReadSequences[conversationId] = Math.Max(_acknowledgedReadSequences.GetValueOrDefault(conversationId), confirmed);
                ApplyReadState(owner, confirmed);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Error marking conversation as read");
            }
            finally
            {
                if (_inflightReadSequences.TryGetValue(conversationId, out inflightSequence) && inflightSequence == readThroughSequence)
                {
                    _inflightReadSequences.Remove(conversationId);
                }
            }
        }

        private void ApplyReadState(ConversationViewModel? conversation, long readSequence)
        {
            if (conversation == null)
            {
                return;
            }

            var latestKnownSequence = conversation.LatestMessageSequence ?? readSequence;
            var nextReadSequence = Math.Max(conversation.LastReadMessageSequence ?? 0, readSequence);
            conversation.LastReadMessageSequence = nextReadSequence;
            conversation.HasUnread = latestKnownSequence > nextReadSequence;
            _eventAggregator.PublishChatUpdated(new ChatUpdatedEvent { Conversation = conversation.ToDto(), });
        }

        private void OnConversationDeleted(object? sender, ConversationDeletedEvent e)
        {
            _unavailableSources[e.ConversationId] = new(null, Deleted: true);
            if (CurrentConversation?.Id != e.ConversationId)
            {
                ForgetSources(e.ConversationId);
                return;
            }

            if (IsDetachedForCompanion) Dispose();
            else _ = HandleDeletedConversationAsync();
        }

        private async Task HandleDeletedConversationAsync()
        {
            await InitializeInstantChat();
            Messages.Clear();
            OnPropertyChanged(nameof(CurrentConversation));
            _inAppNotificationService.Display("This chat was deleted.");
        }

        public async Task EditChat()
        {
            var edited = CurrentConversation;
            var originalId = edited.Id;
            var generation = _chatAuthorization?.AuthorizationGeneration;
            var endpoint = _chatEndpoint?.ApiBaseUrl;
            bool SameSession() => generation == _chatAuthorization?.AuthorizationGeneration && endpoint == _chatEndpoint?.ApiBaseUrl;
            bool StillEditing() => !_isDisposed && ReferenceEquals(edited, CurrentConversation) && edited.Id == originalId;

            var edit = await _dialogService.ShowEditChatDialogAsync(edited.ToDto());
            if (!SameSession() || !StillEditing()) return;

            // The editor refreshes the catalog even if the user cancels.
            NotifyModelInputChanged();
            if (edit == null) return;

            // A Media Library or instant-chat draft has no server conversation yet.
            // Keep its text and selected references in this session; never create a Run
            // (or try to PATCH a null ID) just to choose an editing-capable chat model.
            if (string.IsNullOrWhiteSpace(CurrentConversation.Id))
            {
                CurrentConversation.UpdateFromDto(edit.Conversation);
                edit.ApplyModelOptions?.Invoke();
                OnPropertyChanged(nameof(CurrentConversation));
                NotifyModelInputChanged();
                OnPropertyChanged(nameof(ImageEditingGuidance));
                NotifyPaintedAreaChanged();

                return;
            }

            var update = edit.ToUpdate();
            var updated = await _conversationService.UpdateConversationAsync(update);

            if (!SameSession() || (_isDisposed && _chatAuthorization == null))
                return;

            if (!updated)
            {
                if (StillEditing())
                    _inAppNotificationService.Display("Chat could not be updated.");

                return;
            }

            var updatedConversation = ChatSettingsResult.SavedChanges(update);
            if (StillEditing())
            {
                ApplySavedChatSettings(edit, updatedConversation);
            }

            // The original chat's list row and voice session still need a successful
            // privacy edit if the user navigated away while the save was pending.
            _eventAggregator.PublishChatUpdated(new Events.ChatUpdatedEvent { Conversation = updatedConversation });
        }

        private void ApplySavedChatSettings(ChatSettingsResult edit, ConversationDto updatedConversation)
        {
            if (updatedConversation.Fresh == true || updatedConversation.WorkUpdates == "on_request")
                voiceCallCoordinator?.CancelInsightOffer();

            CurrentConversation.UpdateFromDto(updatedConversation);
            edit.ApplyModelOptions?.Invoke();
            OnPropertyChanged(nameof(CurrentConversation));
            OnPropertyChanged(nameof(CanDelegateInActivity));
            OnPropertyChanged(nameof(ImageEditingGuidance));
            NotifyPaintedAreaChanged();
            _inAppNotificationService.Display("Chat updated successfully");
        }
    }
}
