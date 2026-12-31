using GaiaDesktop.Shared.Services.Audio;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Models.Prompts;
using GaiaDesktop.Shared.Services.Prompts;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Models.Realtime;
using Gaia.Sdk.Contracts.Dto.Realtime;
using Gaia.Sdk.Contracts.Dto.Chat;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Threading;
using Gaia.Sdk.Contracts.Services.Voice;
using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.Shared.Services.Files;
using Gaia.Sdk.Contracts.Dto.Voice;
using GaiaDesktop.Shared.Services.Conversations;
using Gaia.Sdk.Contracts.Models.Conversations;
using GaiaDesktop.Shared.ViewModels.Voice;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Events;

namespace GaiaDesktop.Shared.ViewModels.Pages
{
    public sealed class VoiceChatViewModel : ObservableObject, IVoiceSessionManager
    {
        private const string DeltaType = "delta";
        private const string DisconnectedStatus = "Disconnected";
        private const string ErrorType = "error";
        private const string IntermediateTextType = "intermediate_text";
        private const string MicrophoneUnavailableStatus = "Microphone unavailable";
        private const string ReadyStatus = "Ready";
        private const string ReceivedType = "received";

        private readonly IDispatcherService _dispatcherService;
        private readonly IUserSettingsService _userSettingsService;
        private readonly IDefaultPromptResolver _defaultPromptResolver;
        private readonly IWindowsClipboardService _windowsClipboardService;
        private readonly IRealtimeProviderService _realtimeProviderService;
        private readonly IRealtimeVoiceSessionService _realtimeVoiceSessionService;
        private readonly IConversationService? _conversationService;
        private readonly IVoiceCallCoordinator? _callCoordinator;
        private readonly IEventAggregator? _events;
        private readonly SemaphoreSlim _closeGate = new(1, 1);
        private bool _ending;
        private int _clearRealtimeOnClose;
        private Conversation? _voiceConversation;

        public LiveCallViewModel LiveCall { get; }

        public ObservableCollection<VoiceModelDto> VoiceModels { get; } = new();

        public List<VoiceModelDto> AvailableVoiceModels =>
            VoiceModels.Where(model => string.Equals(model.Provider, SelectedRealtimeProvider?.Name, StringComparison.OrdinalIgnoreCase)).ToList();

        private VoiceModelDto? _selectedVoiceModel;

        public LiveToolHandlingViewModel LiveToolHandling { get; private set; } = new();

        public VoiceModelDto? SelectedVoiceModel
        {
            get => _selectedVoiceModel;

            set
            {
                // ComboBox clears its selection while replacing the provider's models.
                if (value == null && SelectedRealtimeProvider != null && AvailableVoiceModels.Count > 0)
                    return;

                if (!SetVoiceProperty(ref _selectedVoiceModel, value))
                    return;

                LiveToolHandling = new(value);
                _ = UpdatePropertiesAsync(nameof(LiveToolHandling));

                if (value == null)
                    return;

                SetupError = string.Empty;
                Platform = value.Provider;

                if (!_applyingVoiceCatalog)
                    _userSettingsService.Set(UserSettings.RealtimeModel, value.Id);

                _selectedRealtimeProvider = RealtimeProviders.FirstOrDefault(provider => string.Equals(provider.Name, value.Provider, StringComparison.OrdinalIgnoreCase));
                RealtimeVoices = new(value.Voices);
                SelectedRealtimeVoice = value.Voices.FirstOrDefault(voice => voice.Id == value.DefaultVoice) ?? value.Voices.FirstOrDefault();
                _ = UpdatePropertiesAsync(nameof(SelectedRealtimeProvider), nameof(SelectedRealtimeModel));
            }
        }

        private string _connectionStatus = DisconnectedStatus;
        private string _setupError = string.Empty;
        private bool _catalogUnavailable;
        private int _catalogRequest;
        private bool _applyingVoiceCatalog;
        private string _platform = "openai";
        private string _transcript = "";
        private string _messageText = "";
        private string _sessionInstructions = "";
        private bool _isBusy;
        private bool _backgroundModeEnabled = true;
        private ObservableCollection<RealtimeProviderInfoDto> _realtimeProviders = new();
        private ObservableCollection<RealtimeVoiceInfoDto> _realtimeVoices = new();
        private RealtimeProviderInfoDto? _selectedRealtimeProvider;
        private RealtimeVoiceInfoDto? _selectedRealtimeVoice;
        private readonly RealtimeTranscript _realtimeTranscript = new();
        private readonly Voice.RealtimePlayback _playback = new();

        public ObservableCollection<string> Messages { get; } = new();

        public ObservableCollection<string> AudioMessages { get; } = new();

        public ObservableCollection<MessageContentItem> DisplayContent { get; } = new();

        private IRealtimeVoiceSession? _realtimeSession;
        private int _microphoneAttempt;
        private CancellationTokenSource? _cts;
        private readonly IAudioSessionService _audioSession;
        private readonly VoiceFailureDiagnostics _voiceDiagnostics;
        private bool _disposed;

        public IAsyncRelayCommand StartSessionCommand { get; }

        public IAsyncRelayCommand RefreshVoiceModelsCommand { get; }

        public IAsyncRelayCommand EndSessionCommand { get; }

        public IAsyncRelayCommand SendMessageCommand { get; }

        public IRelayCommand CopyMessagesCommand { get; }

        public IRelayCommand CopyTranscriptCommand { get; }

        public IRelayCommand CopyAudioMessagesCommand { get; }

        public string ConnectionStatus
        {
            get => _connectionStatus;
            set
            {
                var microphoneChanged = _connectionStatus == MicrophoneUnavailableStatus || value == MicrophoneUnavailableStatus;
                if (SetVoiceProperty(ref _connectionStatus, value) && microphoneChanged)
                    _ = UpdatePropertiesAsync(nameof(SetupError), nameof(HasSetupError));
            }
        }

        public string SetupError
        {
            get => ConnectionStatus == MicrophoneUnavailableStatus
                ? "Windows could not use the microphone. You can still type. Check your input device and permissions, then reconnect. If the issue persists, restart the app."
                : _setupError;
            private set
            {
                if (SetVoiceProperty(ref _setupError, value))
                    _ = UpdatePropertiesAsync(nameof(HasSetupError));
            }
        }

        public bool HasSetupError => SetupError.Length > 0;

        public bool CatalogUnavailable
        {
            get => _catalogUnavailable;
            private set
            {
                if (SetVoiceProperty(ref _catalogUnavailable, value))
                    _ = UpdatePropertiesAsync(nameof(CanConnect));
            }
        }

        public string Platform
        {
            get => _platform;

            set
            {
                SetVoiceProperty(ref _platform, value);

                if (!_applyingVoiceCatalog && !string.IsNullOrWhiteSpace(value)
                    && _userSettingsService.Get<string>(UserSettings.RealtimeProvider) != value)
                {
                    _userSettingsService.Set(UserSettings.RealtimeProvider, value);
                }
            }
        }

        public ObservableCollection<RealtimeProviderInfoDto> RealtimeProviders
        {
            get => _realtimeProviders;
            set => SetVoiceProperty(ref _realtimeProviders, value);
        }

        public ObservableCollection<RealtimeVoiceInfoDto> RealtimeVoices
        {
            get => _realtimeVoices;
            set => SetVoiceProperty(ref _realtimeVoices, value);
        }

        public RealtimeProviderInfoDto? SelectedRealtimeProvider
        {
            get => _selectedRealtimeProvider;

            set
            {
                if (!SetVoiceProperty(ref _selectedRealtimeProvider, value))
                {
                    return;
                }

                if (value == null)
                {
                    SelectedVoiceModel = null;
                    RealtimeVoices = new ObservableCollection<RealtimeVoiceInfoDto>();
                    SelectedRealtimeVoice = null;
                    _ = UpdatePropertiesAsync(nameof(AvailableVoiceModels), nameof(SelectedRealtimeModel));

                    return;
                }

                Platform = value.Name;
                ApplyProvider(value, null, null);
                _ = UpdatePropertiesAsync(nameof(SelectedRealtimeModel));
            }
        }

        private void ApplyProvider(RealtimeProviderInfoDto provider, string? savedModel, string? savedVoice)
        {
            _ = UpdatePropertiesAsync(nameof(AvailableVoiceModels));
            SelectedVoiceModel = RealtimeProviderSelection.SelectModel(VoiceModels, provider, savedModel);

            if (SelectedVoiceModel != null && (SelectedVoiceModel.IsLive || SelectedVoiceModel.Voices.Count > 0))
            {
                SelectedRealtimeVoice = RealtimeVoices.FirstOrDefault(voice => voice.Id == savedVoice)
                    ?? SelectedRealtimeVoice;
                return;
            }

            RealtimeVoices = new(provider.Voices);
            SelectedRealtimeVoice = RealtimeProviderSelection.SelectVoice(provider, savedVoice);
        }

        public RealtimeVoiceInfoDto? SelectedRealtimeVoice
        {
            get => _selectedRealtimeVoice;

            set
            {
                // Replacing ItemsSource briefly clears ComboBox.SelectedItem before its queued selection update.
                if (value == null && RealtimeVoices.Count > 0)
                    return;

                if (!SetVoiceProperty(ref _selectedRealtimeVoice, value) || value == null)
                {
                    return;
                }

                if (!_applyingVoiceCatalog)
                    _userSettingsService.Set(UserSettings.RealtimeVoice, value.Id);
            }
        }

        public string SelectedRealtimeModel => SelectedVoiceModel?.ProviderModel ?? SelectedRealtimeProvider?.DefaultModel ?? string.Empty;

        public bool ShowRealtimeDetails => SelectedVoiceModel?.IsLive != true;

        public string ModelGuidance => SelectedVoiceModel?.Capabilities switch
        {
            { ContinuousVideo: true, TextContext: true } => "Speak or type during the call. Your camera stays off until you choose to share it.",
            { ContinuousVideo: true } => "Speak naturally, even while GAIA is talking. You can share your camera during the call. Typing is unavailable.",
            { TextContext: true, DelegatedWork: true } => "Speak or type during the call. Camera sharing is unavailable for this call.",
            { TextContext: false, DelegatedWork: true } => "Speak naturally, even while GAIA is talking. Typing is unavailable.",
            _ => "Choose a provider, model and voice before connecting."
        };

        public string MessageText
        {
            get => _messageText;
            set => SetVoiceProperty(ref _messageText, value);
        }

        public string SessionInstructions
        {
            get => _sessionInstructions;
            set => SetVoiceProperty(ref _sessionInstructions, value);
        }

        public string CallInstructionsSummary => string.IsNullOrWhiteSpace(SessionInstructions)
            ? "No additional instructions."
            : SessionInstructions.Trim();

        public string Transcript
        {
            get => _transcript;
            set => SetVoiceProperty(ref _transcript, value);
        }

        public bool BackgroundModeEnabled
        {
            get => _backgroundModeEnabled;
            set => SetVoiceProperty(ref _backgroundModeEnabled, value);
        }

        // A terminal Live event can update the status before the old transport has closed.
        public bool CanConnect => !_disposed && !_ending && !_isBusy && !CatalogUnavailable &&
            _cts == null && _realtimeSession == null && ConnectionStatus == DisconnectedStatus;

        public bool CanDisconnect => ConnectionStatus != DisconnectedStatus;

        public bool CanSendMessage => (ConnectionStatus is ReadyStatus or MicrophoneUnavailableStatus) &&
            (!LiveCall.Enabled || LiveCall.AcceptsText) && !string.IsNullOrWhiteSpace(MessageText);

        public bool CanEditSessionConfiguration => ConnectionStatus == DisconnectedStatus;

        public bool IsSessionActive => ConnectionStatus != DisconnectedStatus;

        public bool ShowShellVoiceDock => BackgroundModeEnabled && IsSessionActive;

        public string BackgroundModeSummary => BackgroundModeEnabled ? "Voice stays live while you navigate. Use the companion window or shell launcher to keep it close." : "Voice is page-only. Leaving this page will end the session.";

        public string ShellStatusText => $"{Platform.ToUpperInvariant()} voice · {ConnectionStatus}";

        public string TranscriptPreview
        {
            get
            {
                var transcript = LiveCall?.CaptionPreview is { Length: > 0 } speaking
                    ? speaking
                    : (Transcript ?? string.Empty).Trim();

                if (string.IsNullOrWhiteSpace(transcript))
                {
                    return ConnectionStatus == ReadyStatus
                        ? "Listening. Your transcript will appear here."
                        : "Your transcript will appear here during the call.";
                }

                // Keep the pop-out current without truncating the source used by Copy.
                const int limit = 180;
                if (transcript.Length <= limit) return transcript.ReplaceLineEndings(" ");

                var start = transcript.Length - (limit - 2);
                // Prefer a complete recent entry. A single long turn may span the
                // whole preview, in which case keep its newest words.
                var tail = transcript.AsSpan(start);
                var boundary = tail.IndexOfAny('\r', '\n');
                if (boundary < 0) boundary = tail[..Math.Min(tail.Length, 24)].IndexOf(' ');
                if (boundary >= 0) start += boundary + 1;
                else if (char.IsLowSurrogate(transcript[start])) start++;
                return "… " + transcript[start..].TrimStart().ReplaceLineEndings(" ");
            }
        }

        public string CombinedMessagesText => string.Join(Environment.NewLine, Messages);

        public string CombinedAudioMessagesText => string.Join(Environment.NewLine, AudioMessages);

        public VoiceChatViewModel(
            IDispatcherService dispatcherService,
            IAudioSessionService audioSessionService,
            IUserSettingsService userSettingsService,
            IDefaultPromptResolver defaultPromptResolver,
            IWindowsClipboardService windowsClipboardService,
            IRealtimeProviderService realtimeProviderService,
            IRealtimeVoiceSessionService realtimeVoiceSessionService,
            IConversationService? conversationService = null,
            IVoiceSessionDataService? voiceSessionData = null,
            IVoiceCallCoordinator? callCoordinator = null,
            IEventAggregator? events = null,
            IImageFileService? imageFiles = null,
            IVoiceRoomAudioFactory? roomAudioFactory = null,
            ILoggerService? loggerService = null,
            GaiaDesktop.Shared.Services.Subagents.ISubagentsService? subagentsService = null,
            GaiaDesktop.Shared.Factories.Interfaces.IChatMessageViewModelFactory? chatMessageViewModelFactory = null,
            ILiveCamera? liveCamera = null,
            GaiaDesktop.Shared.Services.Runs.RunExperienceService? experience = null,
            GaiaDesktop.Shared.Models.Integrations.MailScheduleLookup? mailSchedules = null)
        {
            _dispatcherService = dispatcherService ?? throw new ArgumentNullException(nameof(dispatcherService));
            _audioSession = audioSessionService;
            _voiceDiagnostics = new(loggerService);
            _userSettingsService = userSettingsService ?? throw new ArgumentNullException(nameof(userSettingsService));
            _defaultPromptResolver = defaultPromptResolver ?? throw new ArgumentNullException(nameof(defaultPromptResolver));
            _windowsClipboardService = windowsClipboardService ?? throw new ArgumentNullException(nameof(windowsClipboardService));
            _realtimeProviderService = realtimeProviderService ?? throw new ArgumentNullException(nameof(realtimeProviderService));
            _realtimeVoiceSessionService = realtimeVoiceSessionService ?? throw new ArgumentNullException(nameof(realtimeVoiceSessionService));
            _conversationService = conversationService;
            _callCoordinator = callCoordinator;
            _events = events;

            if (_events != null)
            {
                _events.LogoutRequested += OnLogout;
                _events.ChatUpdated += OnChatUpdated;
            }

            LiveCall = new(dispatcherService, audioSessionService, voiceSessionData, callCoordinator, imageFiles,
                roomAudioFactory, loggerService, windowsClipboardService, subagentsService, chatMessageViewModelFactory, liveCamera, experience)
            {
                MailSchedules = mailSchedules
            };
            LiveCall.PropertyChanged += (sender, change) =>
            {
                if (change.PropertyName == nameof(LiveCall.CaptionText))
                    Transcript = LiveCall.CaptionText;

                if (change.PropertyName == nameof(LiveCall.CaptionPreview))
                    OnPropertyChanged(nameof(TranscriptPreview));

                if (change.PropertyName is nameof(LiveCall.Ready) or nameof(LiveCall.Status) && !_ending)
                {
                    ConnectionStatus = LiveCall.Ready ? ReadyStatus : LiveCall.Status;
                    _ = UpdatePropertiesAsync();
                }
            };
            _platform = _userSettingsService.Get<string>(UserSettings.RealtimeProvider) ?? "openai";
            _audioSession.AudioChunkCaptured += OnAudioChunkCaptured;
            StartSessionCommand = new AsyncRelayCommand(StartSessionAsync, () => CanConnect);
            RefreshVoiceModelsCommand = new AsyncRelayCommand(LoadRealtimeProvidersAsync);
            EndSessionCommand = new AsyncRelayCommand(EndSessionAsync, () => CanDisconnect);
            SendMessageCommand = new AsyncRelayCommand(SendCurrentMessageAsync, () => CanSendMessage);
            CopyMessagesCommand = new RelayCommand(CopyMessages, () => Messages.Count > 0);
            CopyTranscriptCommand = new RelayCommand(CopyTranscript, () => !string.IsNullOrWhiteSpace(Transcript));
            CopyAudioMessagesCommand = new RelayCommand(CopyAudioMessages, () => AudioMessages.Count > 0);
        }

        public async Task HandlePageNavigatedFromAsync()
        {
            LiveCall.StopCamera();

            if (BackgroundModeEnabled || ConnectionStatus == DisconnectedStatus)
            {
                return;
            }

            await CloseAsync("Voice page closed", clearRealtime: true);
        }

        public async Task LoadRealtimeProvidersAsync()
        {
            if (_disposed || IsSessionActive)
                return;

            var request = Interlocked.Increment(ref _catalogRequest);
            RealtimeProvidersResponseDto? response;
            VoiceCatalogDto catalog;
            try
            {
                response = await _realtimeProviderService.GetProvidersAsync();
                catalog = await _realtimeProviderService.GetVoiceModelsAsync();
            }
            catch (Exception error)
            {
                _voiceDiagnostics.Report(VoiceFailureComponent.Startup, error);
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    if (!_disposed && !IsSessionActive && request == _catalogRequest)
                        ClearCatalog("Voice models couldn’t load. Check your connection and try again.");
                });
                return;
            }

            var providers = RealtimeProviderSelection.ForCalls(response, catalog.Models);
            await _dispatcherService.RunOnUIThreadAsync(() => ApplyCatalog(request, providers, catalog));
        }

        private void ApplyCatalog(int request, IReadOnlyList<RealtimeProviderInfoDto> providers, VoiceCatalogDto catalog)
        {
            // Navigation, sign-out or a call can supersede a pending catalog request.
            if (_disposed || IsSessionActive || request != _catalogRequest)
                return;

            var savedProvider = _userSettingsService.Get<string>(UserSettings.RealtimeProvider) ?? Platform;
            var provider = RealtimeProviderSelection.SelectProvider(providers, savedProvider);
            if (provider == null)
            {
                ClearCatalog("No voice providers are available. Check the server’s voice configuration.");
                return;
            }

            // Settings can change while this shared page model is away from the screen.
            var savedModel = _userSettingsService.Get<string>(UserSettings.RealtimeModel);
            if (string.IsNullOrWhiteSpace(savedModel))
                savedModel = SelectedVoiceModel?.Id;

            var savedVoice = _userSettingsService.Get<string>(UserSettings.RealtimeVoice);
            CatalogUnavailable = false;
            SetupError = string.Empty;
            // A partial catalog can require a temporary fallback. Only user choices should persist.
            _applyingVoiceCatalog = true;
            try
            {
                RealtimeProviders = new ObservableCollection<RealtimeProviderInfoDto>(providers);
                VoiceModels.Clear();

                foreach (var model in RealtimeProviderSelection.AvailableModels(catalog))
                    VoiceModels.Add(model);

                _selectedRealtimeProvider = provider;
                _ = UpdatePropertiesAsync(nameof(SelectedRealtimeProvider), nameof(SelectedRealtimeModel));
                Platform = provider.Name;
                ApplyProvider(provider, savedModel, savedVoice);
            }
            finally
            {
                _applyingVoiceCatalog = false;
            }
        }

        private void ClearCatalog(string message)
        {
            CatalogUnavailable = true;
            VoiceModels.Clear();
            RealtimeProviders.Clear();
            SelectedVoiceModel = null;
            SelectedRealtimeProvider = null;
            SetupError = message;
        }

        public Task StartSession() => StartSessionAsync();

        public Task EndSession() => EndSessionAsync();

        public async Task SendTextMessage(string text)
        {
            MessageText = text;
            await SendCurrentMessageAsync();
        }

        private async Task StartSessionAsync()
        {
            if (!CanConnect)
            {
                return;
            }

            await ConnectAsync();
        }

        private async Task EndSessionAsync()
        {
            if (ConnectionStatus == DisconnectedStatus)
            {
                return;
            }

            await CloseAsync("User requested end session", clearRealtime: true);
        }

        private async Task SendCurrentMessageAsync()
        {
            if (!CanSendMessage)
            {
                return;
            }

            var draft = MessageText;
            var current = _realtimeSession;

            try
            {
                if (current == null)
                    throw new IOException("Voice is disconnected.");

                await current.SendTextAsync(draft.Trim(), Platform, _cts?.Token ?? CancellationToken.None);
                await AppendMessageAsync(draft.Trim(), "sent", current);

                if (ReferenceEquals(current, _realtimeSession) && MessageText == draft)
                    MessageText = string.Empty;
            }
            catch (Exception exception)
            {
                await AppendMessageAsync(exception.Message, ErrorType, current, retainLiveSendError: true);
            }

            await UpdatePropertiesAsync(nameof(MessageText), nameof(CanSendMessage));
        }

        private async Task ConnectAsync()
        {
            // End, logout and navigation must be able to cancel even the first queued UI update.
            var lifetime = new CancellationTokenSource();
            var callToken = lifetime.Token;
            _cts = lifetime;

            try
            {
                _isBusy = true;
                _ending = false;
                SetupError = string.Empty;
                _voiceDiagnostics.Reset();
                ConnectionStatus = "Connecting";

                await PrepareConnectionAsync(callToken);
                callToken.ThrowIfCancellationRequested();
                var (conversationId, insightConversationId) = await CreateVoiceConversationAsync(callToken);
                callToken.ThrowIfCancellationRequested();
                var selectedModel = SelectedVoiceModel;
                if (selectedModel?.IsLive == true && conversationId == null)
                    throw new InvalidOperationException("Live requires an owned conversation.");

                var connected = selectedModel != null && conversationId != null
                    ? await _realtimeVoiceSessionService.ConnectVoiceAsync(selectedModel, conversationId, cancellationToken: callToken)
                    : await _realtimeVoiceSessionService.ConnectAsync(Platform, conversationId, callToken);

                if (lifetime.IsCancellationRequested || _ending)
                {
                    await connected.DisposeAsync();

                    if (ReferenceEquals(lifetime, _cts))
                        await CloseAsync("Startup cancelled");

                    return;
                }

                await StartConnectedSessionAsync(connected, insightConversationId, selectedModel, callToken);
            }
            catch (OperationCanceledException) when (callToken.IsCancellationRequested || _ending || _disposed)
            {
                // Hanging up during connection is a normal end to a call.
            }
            catch (Exception ex)
            {
                _voiceDiagnostics.Report(VoiceFailureComponent.Startup, ex);

                if (SelectedVoiceModel?.IsLive == true)
                    await _dispatcherService.RunOnUIThreadAsync(() => LiveCall.ReportFailure("The voice call could not start."));

                await CloseAsync("startup_failed");
                ConnectionStatus = DisconnectedStatus;
                await AppendMessageAsync($"Connection error: {ex.Message}", ErrorType);
            }
            finally
            {
                _isBusy = false;
                await UpdatePropertiesAsync(nameof(CanConnect), nameof(CanDisconnect), nameof(CanSendMessage));
            }
        }

        private async Task PrepareConnectionAsync(CancellationToken callToken)
        {
            if (SelectedVoiceModel?.IsLive == true)
            {
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    if (!callToken.IsCancellationRequested)
                        LiveCall.Begin(null);
                });
                callToken.ThrowIfCancellationRequested();
                ConnectionStatus = "Connecting";
            }

            await UpdatePropertiesAsync(nameof(CanConnect), nameof(CanDisconnect));
            callToken.ThrowIfCancellationRequested();

            if (_callCoordinator != null)
                await _callCoordinator.AcquireAsync(this, () => CloseAsync("Another voice call started"), callToken);

            _playback.Reset();

            if (SelectedVoiceModel?.IsLive != true)
            {
                _realtimeTranscript.Clear();
                Transcript = "";
            }

            await AppendMessageAsync("Attempting to connect...", "info");
        }

        private async Task<(string? ConversationId, string? InsightConversationId)> CreateVoiceConversationAsync(CancellationToken callToken)
        {
            if (_conversationService == null)
                return (null, null);

            var instructions = await ResolveRealtimeInstructionsAsync(SelectedVoiceModel?.IsLive != true);
            callToken.ThrowIfCancellationRequested();
            var conversation = await _conversationService.CreateConversationAsync(new CreateConversationParams
            {
                Title = "Voice conversation",
                Model = _userSettingsService.Get<string>(UserSettings.ChatModel),
                Instructions = instructions,
                Tools = SelectedVoiceModel?.IsLive == true ? BuildSelectedTools() : null
            });
            callToken.ThrowIfCancellationRequested();
            var conversationId = conversation?.Id ?? throw new InvalidOperationException("The voice conversation could not be created.");
            _voiceConversation = conversation;
            var allowInsights = conversation is { Fresh: false, ProjectId: null, WorkUpdates: null or "inherit" }
                && string.IsNullOrEmpty(conversation.AssistantId);
            return (conversationId, allowInsights ? conversationId : null);
        }

        private async Task StartConnectedSessionAsync(IRealtimeVoiceSession connected, string? insightConversationId,
            VoiceModelDto? selectedModel, CancellationToken callToken)
        {
            _realtimeSession = connected;
            bool OwnsCall() => !callToken.IsCancellationRequested && !_ending && ReferenceEquals(connected, _realtimeSession);

            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (OwnsCall())
                    LiveCall.Begin(connected as ILiveVoiceSession, insightConversationId, selectedModel);
            });

            if (!OwnsCall())
                return;

            if (connected.IsOpen)
            {
                ConnectionStatus = "Configuring";
                await UpdatePropertiesAsync();
                await AppendMessageAsync("WebSocket connection opened.", "info", connected);

                if (!OwnsCall())
                    return;

                await SendRealtimeConfigureAsync(connected, callToken);

                if (!OwnsCall())
                    return;

                // Live socket/audio processing must not inherit the view's dispatcher context.
                _ = connected is ILiveVoiceSession
                    ? Task.Run(() => ReceiveLoopAsync(connected, callToken), callToken)
                    : ReceiveLoopAsync(connected, callToken);
            }
            else
            {
                ConnectionStatus = DisconnectedStatus;
                await AppendMessageAsync("Failed to connect.", ErrorType);
                await CloseAsync("Connection unavailable");
            }
        }

        private async Task CloseAsync(string reason, IRealtimeVoiceSession? expectedSession = null, bool clearRealtime = false)
        {
            var session = _realtimeSession;
            var cts = _cts;

            if (expectedSession != null && !ReferenceEquals(expectedSession, session))
                return;

            // End or page navigation can join a shutdown already draining the same socket.
            // The caller that owns the close gate must honor either request before Start is enabled.
            if (clearRealtime)
                Interlocked.Exchange(ref _clearRealtimeOnClose, 1);

            _ending = true;
            _playback.Reset();
            _audioSession.SetMicrophoneMuted(true);
            _audioSession.StopRecording();
            _audioSession.ClearPlayer();
            await _closeGate.WaitAsync();

            try
            {
                if (!_ending || !OwnsCapturedCall(session, cts))
                    return;

                if (session == null)
                    cts?.Cancel();

                Exception? cleanupFailure = null;
                try
                {
                    if (session != null)
                        cleanupFailure = await CloseSessionAsync(reason, session, cts);
                }
                finally
                {
                    cts?.Dispose();

                    if (OwnsCapturedCall(session, cts))
                    {
                        _realtimeSession = null;
                        _cts = null;
                        _voiceConversation = null;
                        await _dispatcherService.RunOnUIThreadAsync(() => FinishClose(reason, session, cleanupFailure));
                    }
                }
            }
            finally
            {
                _closeGate.Release();
                await UpdatePropertiesAsync();
            }
        }

        private bool OwnsCapturedCall(IRealtimeVoiceSession? session, CancellationTokenSource? cts) =>
            ReferenceEquals(session, _realtimeSession) && ReferenceEquals(cts, _cts);

        private async Task<Exception?> CloseSessionAsync(string reason, IRealtimeVoiceSession session, CancellationTokenSource? cts)
        {
            Exception? cleanupFailure = null;
            try
            {
                if (session is ILiveVoiceSession)
                    await ReportFinalPlaybackAsync(session, cts);

                // A failed best-effort report must not spend the End/Close budget.
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                await session.CloseAsync(reason, timeout.Token);
            }
            catch
            {
                // The authoritative terminal reason is reconciled separately.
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
                    if (OwnsCapturedCall(session, cts))
                        _voiceDiagnostics.Report(VoiceFailureComponent.Cleanup, exception);
                }
            }

            return cleanupFailure;
        }

        private async Task ReportFinalPlaybackAsync(IRealtimeVoiceSession session, CancellationTokenSource? cts)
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
                if (OwnsCapturedCall(session, cts))
                {
                    LiveCall.StopAudio();
                    _voiceDiagnostics.Report(VoiceFailureComponent.Cleanup, exception);
                }
            }
        }

        private void FinishClose(string reason, IRealtimeVoiceSession? session, Exception? cleanupFailure)
        {
            if (_realtimeSession != null || _cts != null)
                return;

            if (cleanupFailure != null && session is ILiveVoiceSession)
                LiveCall.ReportFailure("The call ended, but local cleanup could not complete.");
            else if (LiveCall.Enabled)
                LiveCall.StopAudio();

            // Finish clearing this call before enabling Start. Live keeps its history and draft.
            if (Interlocked.Exchange(ref _clearRealtimeOnClose, 0) != 0 && !LiveCall.Enabled)
            {
                ClearRealtimeMessages();
            }
            else
            {
                Messages.Add($"Info: WebSocket connection closed: {reason}");

                if (Messages.Count > 20)
                    Messages.RemoveAt(0);
            }

            ConnectionStatus = DisconnectedStatus;
            _ending = false;
            _callCoordinator?.Release(this);
        }

        private void OnChatUpdated(object? sender, ChatUpdatedEvent args)
        {
            if (_voiceConversation is { } chat && chat.Id == args.Conversation.Id && !_ending &&
                (args.Conversation.FreshChanged || args.Conversation.WorkUpdatesChanged ||
                    args.Conversation.Fresh.HasValue && args.Conversation.Fresh != chat.Fresh ||
                    args.Conversation.WorkUpdates != null && args.Conversation.WorkUpdates != chat.WorkUpdates))
            {
                _callCoordinator?.CancelInsightOffer();
                _ = CloseAsync("Chat privacy changed. Reconnect to use the new settings.");
            }
        }

        private void CancelCurrentCall()
        {
            // CloseAsync owns the lifetime until the socket and audio have finished draining.
            var lifetime = _cts;
            if (lifetime == null)
                return;

            try
            {
                lifetime.Cancel();
            }
            catch (ObjectDisposedException) when (lifetime.IsCancellationRequested)
            {
                // An overlapping hangup has already cancelled and released this call.
            }
        }

        private void OnLogout(object? sender, LogoutRequestedEvent args)
        {
            Interlocked.Increment(ref _catalogRequest);
            CancelCurrentCall();
            _ = CloseAsync("Signed out");
            LiveCall.Begin(null);
            MessageText = "";
            _realtimeTranscript.Clear();
            Transcript = "";
            DisplayContent.Clear();
            Messages.Clear();
            AudioMessages.Clear();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (_events != null)
            {
                _events.LogoutRequested -= OnLogout;
                _events.ChatUpdated -= OnChatUpdated;
            }

            CancelCurrentCall();
            _ = CloseAsync("Voice session disposed");
            LiveCall.Dispose();
            _audioSession.AudioChunkCaptured -= OnAudioChunkCaptured;
            _audioSession.Dispose();
            GC.SuppressFinalize(this);
        }

        private async Task SendRealtimeConfigureAsync(IRealtimeVoiceSession session, CancellationToken callToken)
        {
            if (!session.IsOpen)
            {
                return;
            }

            var payload = await BuildRealtimeConfigurePayloadAsync(callToken);
            callToken.ThrowIfCancellationRequested();
            await session.ConfigureAsync(payload, callToken);
            await AppendMessageAsync("Sent realtime.configure.", "sent", session);
        }

        private async Task<RealtimeVoiceConfigureOptions> BuildRealtimeConfigurePayloadAsync(CancellationToken callToken)
        {
            var tools = BuildSelectedTools();
            var instructions = SelectedVoiceModel?.IsLive == true ? null : await ResolveRealtimeInstructionsAsync();

            return new RealtimeVoiceConfigureOptions
            {
                UseAudio = true,
                ClientTransports = LiveCall.ClientTransports,
                DelegationMode = LiveToolHandling.Mode,
                SupportsSubagents = LiveCall.SupportsSubagents,
                SupportsAgentTeams = SelectedVoiceModel?.IsLive == true && await LiveCall.SupportsAgentTeamsAsync(callToken),
                Instructions = instructions,
                VoiceInstructions = SelectedVoiceModel?.IsLive == true && !string.IsNullOrWhiteSpace(SessionInstructions) ? SessionInstructions.Trim() : null,
                Tools = tools,
                Voice = SelectedRealtimeVoice?.Id ?? _userSettingsService.Get<string>(UserSettings.RealtimeVoice),
                Model = SelectedVoiceModel?.ProviderModel,
            };
        }

        private ToolReference[]? BuildSelectedTools()
        {
            var toolsEnabled = _userSettingsService.Get<bool>(UserSettings.ToolsEnabled);

            if (!toolsEnabled)
            {
                return null;
            }

            var selectedTools = (_userSettingsService.Get<string>(UserSettings.SelectedTools) ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(GaiaDesktop.Shared.Models.Chat.Interactive.InteractiveTools.Regular).ToArray();

            return selectedTools.Length == 0 ? Array.Empty<ToolReference>() : selectedTools.Select(name => new ToolReference { Name = name }).ToArray();
        }

        private async Task<string?> ResolveRealtimeInstructionsAsync(bool includeCallInstructions = true)
        {
            if (includeCallInstructions && !string.IsNullOrWhiteSpace(SessionInstructions))
            {
                return SessionInstructions.Trim();
            }

            var resolution = await _defaultPromptResolver.ResolveAsync();

            switch (resolution.Status)
            {
                case DefaultPromptResolutionStatus.Resolved:
                    return string.IsNullOrWhiteSpace(resolution.Instructions) ? null : resolution.Instructions.Trim();
                case DefaultPromptResolutionStatus.MissingVariables:
                    await AppendMessageAsync("Default instructions need variable values. Update them in Settings; the session will continue without the template.", "info");
                    break;
                case DefaultPromptResolutionStatus.Deleted:
                    await AppendMessageAsync("The default prompt is no longer available and was cleared.", "info");
                    break;
                case DefaultPromptResolutionStatus.Unavailable:
                    await AppendMessageAsync("Default instructions could not be loaded. Check your connection; the session will continue without the template.", "info");
                    break;
            }

            return null;
        }

        private async Task ReceiveLoopAsync(IRealtimeVoiceSession session, CancellationToken cancellationToken)
        {
            try
            {
                while (session.IsOpen)
                {
                    var message = await session.ReceiveAsync(cancellationToken);

                    if (!ReferenceEquals(session, _realtimeSession))
                        return;

                    if (message.Kind == RealtimeVoiceSessionMessageKind.Close)
                    {
                        await HandleServerCloseAsync(session, cancellationToken);
                        return;
                    }

                    await ProcessMessageAsync(message);
                }

                // A terminal Live event can end the logical session before a socket Close frame.
                // Only the owning receive loop may release its audio, timer and call lease.
                if (!_ending && !cancellationToken.IsCancellationRequested)
                    await CloseAsync("Server ended the voice session", session);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException
                && (cancellationToken.IsCancellationRequested || _ending || _disposed))
            {
                // Expected during page/session teardown.
            }
            catch (Exception ex)
            {
                await HandleReceiveFailureAsync(session, ex, cancellationToken);
            }
        }

        private Task HandleServerCloseAsync(IRealtimeVoiceSession session, CancellationToken token)
        {
            // During a local hangup this frame acknowledges the close already in progress.
            return _ending || token.IsCancellationRequested
                ? Task.CompletedTask
                : CloseAsync("Server closed the connection", session, clearRealtime: true);
        }

        private async Task ProcessMessageAsync(RealtimeVoiceSessionMessage message)
        {
            if (message.LiveEvent is { } liveEvent && LiveCall.Enabled)
            {
                await ApplyLiveEventAsync(liveEvent);
            }
            else if (message.Kind == RealtimeVoiceSessionMessageKind.Text && message.Text != null)
            {
                await HandleTextMessageAsync(message.Text);
            }
            else if (message.Kind == RealtimeVoiceSessionMessageKind.Binary && message.Binary != null)
            {
                await HandleBinaryMessageAsync(message.Binary);
            }
        }

        private async Task HandleReceiveFailureAsync(IRealtimeVoiceSession session, Exception ex, CancellationToken cancellationToken)
        {
            if (!ReferenceEquals(session, _realtimeSession) || cancellationToken.IsCancellationRequested)
                return;

            _voiceDiagnostics.Report(VoiceFailureComponent.Receive, ex);

            if (LiveCall.Enabled)
            {
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    if (ReferenceEquals(session, _realtimeSession) && !cancellationToken.IsCancellationRequested && !_ending)
                        LiveCall.ReportFailure(ex.Message);
                });
            }

            await AppendMessageAsync($"WebSocket error: {ex.Message}", ErrorType, session);
            await CloseAsync("Exception in ReceiveLoop", session, clearRealtime: true);
        }

        private async Task ApplyLiveEventAsync(JsonElement value)
        {
            if (_ending && value.TryGetProperty("type", out var type) && type.GetString() == "voice.session.ready")
                return;

            var owner = _realtimeSession;
            var wasReady = LiveCall.Ready;
            await LiveCall.ApplyAsync(value);

            if (!wasReady && LiveCall.Ready && !LiveCall.UsesRtc && !_ending &&
                owner != null && ReferenceEquals(owner, _realtimeSession))
                await _audioSession.StartRecordingAsync();
        }

        private async Task HandleTextMessageAsync(string data)
        {
            try
            {
                var jsonData = JsonSerializer.Deserialize<JsonElement>(data);

                if (LiveCall.Enabled)
                {
                    await ApplyLiveEventAsync(jsonData);

                    return;
                }

                await HandleRealtimeMessageAsync(data, jsonData);
            }
            catch (Exception ex)
            {
                // The owning receive loop must stop a failed Live output device, not keep feeding it.
                if (LiveCall.Enabled)
                    throw;

                await AppendMessageAsync($"Received invalid JSON: {data}. Error: {ex.Message}", ErrorType);
            }
        }

        private async Task HandleRealtimeMessageAsync(string data, JsonElement jsonData)
        {
            var type = jsonData.GetProperty("type").GetString();
            if (type == ErrorType && ConnectionStatus == "Configuring" && !_ending && _realtimeSession is { } session)
            {
                SetupError = RealtimeSetupFailure.Describe(jsonData);
                await CloseAsync("Realtime setup failed", session);
                return;
            }

            if (_ending)
                return;

            var accepted = _playback.Accept(type, jsonData, out var clearOutput);
            if (clearOutput)
            {
                _audioSession.ClearPlayer();
                _realtimeTranscript.FinishPreview();
            }
            if (!accepted)
                return;

            var owner = _realtimeSession;
            var received = $"{type}\n{data}";
            if (type == "realtime.configured" && owner != null)
            {
                await StartRealtimeMicrophoneAsync(owner, _cts, received);
                return;
            }

            await AppendMessageAsync(received, ReceivedType, owner);
            if (_ending || !ReferenceEquals(owner, _realtimeSession))
                return;

            if ((type is "conversation.entry.delta" or "conversation.entry.content_item.updated"
                or "conversation.entry.completed" or "conversation.message.persisted")
                && _realtimeTranscript.Apply(jsonData))
            {
                Transcript = _realtimeTranscript.Text;
            }

            await DispatchRealtimeEventAsync(type, jsonData, owner);
        }

        private async Task StartRealtimeMicrophoneAsync(IRealtimeVoiceSession owner, CancellationTokenSource? lifetime, string received)
        {
            // Retire the previous worker's failure callback before yielding to any UI work.
            var attempt = Interlocked.Increment(ref _microphoneAttempt);
            bool OwnsAttempt() => !_disposed && !_ending && OwnsCapturedCall(owner, lifetime)
                && lifetime?.IsCancellationRequested != true && attempt == Volatile.Read(ref _microphoneAttempt);

            async Task ReportFailureAsync(Exception error)
            {
                try
                {
                    await _dispatcherService.RunOnUIThreadAsync(() =>
                    {
                        if (!OwnsAttempt())
                            return;

                        // The connection can still send text and play responses.
                        _voiceDiagnostics.Report(VoiceFailureComponent.Capture, error);
                        ConnectionStatus = MicrophoneUnavailableStatus;
                    });
                }
                catch (Exception dispatchError)
                {
                    // A device callback can arrive after the window stops accepting UI work.
                    _voiceDiagnostics.Report(VoiceFailureComponent.Presentation, dispatchError);
                }
            }

            await AppendMessageAsync(received, ReceivedType, owner);
            if (!OwnsAttempt())
                return;

            ConnectionStatus = ReadyStatus;
            await UpdatePropertiesAsync(nameof(ConnectionStatus), nameof(CanConnect), nameof(CanDisconnect), nameof(CanSendMessage));
            await AppendMessageAsync("Realtime session configured. Starting audio recording.", "info", owner);
            if (!OwnsAttempt())
                return;

            try
            {
                await _audioSession.StartRecordingAsync(error => _ = ReportFailureAsync(error));
            }
            catch (Exception error)
            {
                await ReportFailureAsync(error);
            }
        }

        private async Task DispatchRealtimeEventAsync(string? type, JsonElement jsonData, IRealtimeVoiceSession? owner)
        {
            switch (type)
            {
                case "session.created":
                    await AppendMessageAsync("Provider session created.", "info");
                    break;
                case "session.updated":
                    await AppendMessageAsync("Provider session updated.", "info");
                    break;
                case "response.output_audio_transcript.delta":
                    if (TryGetStringProperty(jsonData, DeltaType) is { } delta && _realtimeTranscript.AppendPreview(delta))
                        Transcript = _realtimeTranscript.Text;

                    break;
                case "conversation.entry.delta":
                    await ApplyMessageDeltaAsync(jsonData);
                    break;
                case "conversation.entry.content_item.updated":
                    await ApplyContentItemUpdatedAsync(jsonData);
                    break;
                case "conversation.entry.completed":
                case "conversation.message.persisted":
                    await ApplyCompletedMessageAsync(jsonData);
                    break;
                case "response.output_audio.delta":
                    await PlayRealtimeAudioAsync(jsonData, owner);
                    break;
                case "realtime.response.continuation.waiting_for_playback":
                    if (_realtimeSession is { } active && _cts is { } call)
                        _ = _playback.WaitAsync(jsonData, active, _audioSession, _voiceDiagnostics, call.Token);
                    break;
                case "input_audio_buffer.speech_started":
                    await AppendAudioMessageAsync("<< Speech Started >>", "info");
                    break;
                case "response.done":
                    _realtimeTranscript.FinishPreview();
                    await AppendMessageAsync("Response completed.", "info");
                    break;
                case ErrorType:
                    await AppendMessageAsync(TryGetStringProperty(jsonData, "data") ?? "Realtime session error.", ErrorType);
                    break;
                default:
                    // Unhandled type
                    break;
            }
        }

        private async Task PlayRealtimeAudioAsync(JsonElement jsonData, IRealtimeVoiceSession? owner)
        {
            var audioBase64 = TryGetStringProperty(jsonData, DeltaType);
            if (string.IsNullOrWhiteSpace(audioBase64))
                return;

            try
            {
                await _audioSession.PlayAudioFromBase64(audioBase64);
            }
            catch (Exception error)
            {
                if (ReferenceEquals(owner, _realtimeSession))
                {
                    _playback.Interrupt();
                    _audioSession.ClearPlayer();
                    _voiceDiagnostics.Report(VoiceFailureComponent.Playback, error);
                }
            }
        }

        private async Task ApplyMessageDeltaAsync(JsonElement jsonData)
        {
            if (!jsonData.TryGetProperty(DeltaType, out var deltaProperty) || deltaProperty.ValueKind != JsonValueKind.String)
            {
                return;
            }

            var role = TryGetStringProperty(jsonData, "entryRole") ?? TryGetStringProperty(jsonData, "role");

            if (!string.Equals(role, "assistant", StringComparison.Ordinal))
            {
                return;
            }

            var contentType = string.Equals(TryGetStringProperty(jsonData, "contentType"), IntermediateTextType, StringComparison.Ordinal) ? IntermediateTextType : "text";

            if (string.Equals(contentType, IntermediateTextType, StringComparison.Ordinal) && !_userSettingsService.Get<bool>(UserSettings.ShowIntermediateMessages))
            {
                return;
            }

            var contentItemId = TryGetStringProperty(jsonData, "contentItemId") ?? TryGetStringProperty(jsonData, "messageId");
            var delta = deltaProperty.GetString() ?? string.Empty;
            await _dispatcherService.RunOnUIThreadAsync(() => ApplyDisplayContentDelta(contentType, delta, contentItemId));
        }

        private async Task ApplyContentItemUpdatedAsync(JsonElement jsonData)
        {
            var role = TryGetStringProperty(jsonData, "entryRole") ?? TryGetStringProperty(jsonData, "role");

            if (!string.Equals(role, "assistant", StringComparison.Ordinal) || !jsonData.TryGetProperty("contentItem", out var contentItemProperty) || contentItemProperty.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            var contentItem = JsonSerializer.Deserialize<MessageContentItem>(contentItemProperty.GetRawText());

            if (contentItem == null)
            {
                return;
            }

            contentItem.ContentItemId ??= TryGetStringProperty(jsonData, "contentItemId") ?? TryGetStringProperty(jsonData, "messageId");

            if (string.Equals(contentItem.Type, IntermediateTextType, StringComparison.Ordinal) && !_userSettingsService.Get<bool>(UserSettings.ShowIntermediateMessages))
            {
                return;
            }

            await _dispatcherService.RunOnUIThreadAsync(() => UpsertDisplayContent(contentItem));
        }

        private async Task ApplyIntermediateDeltaAsync(JsonElement jsonData)
        {
            if (!jsonData.TryGetProperty(DeltaType, out var deltaProperty) || deltaProperty.ValueKind != JsonValueKind.String)
            {
                return;
            }

            var contentItemId = TryGetStringProperty(jsonData, "contentItemId");
            var delta = deltaProperty.GetString() ?? string.Empty;
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                var item = DisplayContent.LastOrDefault(content => content.Type == IntermediateTextType && (string.IsNullOrEmpty(contentItemId) || content.ContentItemId == contentItemId));

                if (item == null)
                {
                    DisplayContent.Add(new MessageContentItem { Type = IntermediateTextType, ContentItemId = contentItemId, Text = delta, });

                    return;
                }

                item.Text += delta;
            });
        }

        private void ApplyDisplayContentDelta(string contentType, string delta, string? contentItemId)
        {
            var item = DisplayContent.LastOrDefault(content => content.Type == contentType && (string.IsNullOrEmpty(contentItemId) || content.ContentItemId == contentItemId));

            if (item == null)
            {
                DisplayContent.Add(new MessageContentItem { Type = contentType, ContentItemId = contentItemId, Text = delta, });

                return;
            }

            item.ContentItemId = contentItemId ?? item.ContentItemId;
            item.Text += delta;
        }

        private async Task ApplyIntermediateCompletedAsync(JsonElement jsonData)
        {
            if ((!jsonData.TryGetProperty("content", out var contentProperty) || contentProperty.ValueKind != JsonValueKind.Array) && (!jsonData.TryGetProperty("message", out var messageProperty) || !messageProperty.TryGetProperty("content", out contentProperty) || contentProperty.ValueKind != JsonValueKind.Array))
            {
                return;
            }

            var contentItems = JsonSerializer.Deserialize<List<MessageContentItem>>(contentProperty.GetRawText()) ?? new List<MessageContentItem>();
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                foreach (var contentItem in contentItems.Where(item => item.Type == IntermediateTextType && !string.IsNullOrWhiteSpace(item.Text)))
                {
                    UpsertDisplayContent(contentItem);
                }
            });
        }

        private async Task ApplyToolInvocationAsync(JsonElement jsonData)
        {
            if (!jsonData.TryGetProperty("toolInvocation", out var toolInvocationProperty) || toolInvocationProperty.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            var contentItem = JsonSerializer.Deserialize<MessageContentItem>(toolInvocationProperty.GetRawText());

            if (contentItem == null)
            {
                return;
            }

            await _dispatcherService.RunOnUIThreadAsync(() => UpsertDisplayContent(contentItem));
        }

        private async Task ApplyCompletedMessageAsync(JsonElement jsonData)
        {
            if (!jsonData.TryGetProperty("message", out var messageProperty) || !messageProperty.TryGetProperty("content", out var contentProperty) || contentProperty.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            var contentItems = JsonSerializer.Deserialize<List<MessageContentItem>>(contentProperty.GetRawText()) ?? new List<MessageContentItem>();
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                DisplayContent.Clear();

                foreach (var contentItem in contentItems)
                {
                    DisplayContent.Add(contentItem);
                }
            });
        }

        private void UpsertDisplayContent(MessageContentItem contentItem)
        {
            var existingItem = DisplayContent.FirstOrDefault(item => (!string.IsNullOrEmpty(contentItem.ToolInvocationId) && item.ToolInvocationId == contentItem.ToolInvocationId) || (!string.IsNullOrEmpty(contentItem.ContentItemId) && item.Type == contentItem.Type && item.ContentItemId == contentItem.ContentItemId));

            if (existingItem != null)
            {
                var index = DisplayContent.IndexOf(existingItem);
                DisplayContent[index] = contentItem;

                return;
            }

            DisplayContent.Add(contentItem);
        }

        private static string? TryGetStringProperty(JsonElement element, string propertyName)
        {
            return element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String ? property.GetString() : null;
        }

        private async Task HandleBinaryMessageAsync(byte[] data)
        {
            await AppendMessageAsync($"Received binary data ({data.Length} bytes).", ReceivedType);
            // Handle binary data if needed.
        }

        private async Task SendTextMessageAsync(string text)
        {
            if (_realtimeSession == null || !_realtimeSession.IsOpen)
                return;

            await _realtimeSession.SendTextAsync(text, Platform, _cts?.Token ?? CancellationToken.None);
        }

        private async Task SendBinaryMessageAsync(byte[] data)
        {
            if (_realtimeSession == null || !_realtimeSession.IsOpen)
                return;

            await _realtimeSession.SendAudioAsync(data, _cts?.Token ?? CancellationToken.None);
        }

        private async void OnAudioChunkCaptured(byte[] pcm16Array) => await SendCapturedAudioAsync(pcm16Array);

        private async Task SendCapturedAudioAsync(byte[] pcm16Array)
        {
            var session = _realtimeSession;
            var lifetime = _cts;

            if (session == null || !session.IsOpen || _ending || (LiveCall.Enabled && !LiveCall.Ready))
            {
                return;
            }

            try
            {
                await session.SendAudioAsync(pcm16Array, lifetime?.Token ?? CancellationToken.None);

                if (!LiveCall.Enabled)
                    await AppendAudioMessageAsync($"Sent audio chunk ({pcm16Array.Length} bytes)", "sent");
            }
            catch (Exception exception)
            {
                await HandleCaptureFailureAsync(session, lifetime, exception);
            }
        }

        private async Task HandleCaptureFailureAsync(IRealtimeVoiceSession session, CancellationTokenSource? lifetime, Exception exception)
        {
            if (!OwnsCapturedCall(session, lifetime) || _ending || _disposed)
                return;

            if (exception is OperationCanceledException && lifetime?.IsCancellationRequested == true)
                return;

            var reported = false;
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                // The failed send belongs only to its captured session/lifetime.
                if (!OwnsCapturedCall(session, lifetime) || _ending || _disposed)
                    return;

                _voiceDiagnostics.Report(VoiceFailureComponent.CaptureSend, exception);

                if (session is ILiveVoiceSession)
                    LiveCall.ReportFailure("The microphone connection failed. The call has ended.");

                reported = true;
            });

            if (!reported)
                return;

            await AppendMessageAsync(session is ILiveVoiceSession ? "The microphone connection failed. The call has ended." : exception.Message, ErrorType, session);
            await CloseAsync("capture_send_failed", session);
        }

        private async Task AppendMessageAsync(string message, string type = "info",
            IRealtimeVoiceSession? expectedSession = null, bool retainLiveSendError = false)
        {
            var prefixMap = new Dictionary<string, string>
            {
                {
                    "sent",
                    "Sent: "
                },
                {
                    ReceivedType,
                    "Received: "
                },
                {
                    "info",
                    "Info: "
                },
                {
                    ErrorType,
                    "Error: "
                }
            };
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (expectedSession != null)
                {
                    var active = ReferenceEquals(expectedSession, _realtimeSession) && !_ending;
                    // Live can end before acknowledging a send. Keep that error with the retained draft.
                    var retained = retainLiveSendError && (_ending || _cts == null) &&
                        expectedSession is ILiveVoiceSession live && LiveCall.IsDisplayingSession(live);

                    if (_disposed || (!active && !retained))
                        return;
                }

                Messages.Add($"{prefixMap[type]}{message}");

                if (Messages.Count > 20)
                {
                    Messages.RemoveAt(0);
                }
            });
        }

        private async Task AppendAudioMessageAsync(string message, string type = "info")
        {
            var prefixMap = new Dictionary<string, string>
            {
                {
                    "sent",
                    "Sent: "
                },
                {
                    ReceivedType,
                    "Received: "
                },
                {
                    "info",
                    "Info: "
                },
                {
                    ErrorType,
                    "Error: "
                }
            };
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                AudioMessages.Add($"{prefixMap[type]}{message}");

                if (AudioMessages.Count > 20)
                {
                    AudioMessages.RemoveAt(0);
                }
            });
        }

        private void CopyMessages()
        {
            if (Messages.Count == 0)
            {
                return;
            }

            _windowsClipboardService.CopyToClipboard(CombinedMessagesText);
        }

        private void CopyTranscript()
        {
            if (string.IsNullOrWhiteSpace(Transcript))
            {
                return;
            }

            _windowsClipboardService.CopyToClipboard(Transcript);
        }

        private void CopyAudioMessages()
        {
            if (AudioMessages.Count == 0)
            {
                return;
            }

            _windowsClipboardService.CopyToClipboard(CombinedAudioMessagesText);
        }

        private void ClearRealtimeMessages()
        {
            _realtimeTranscript.Clear();
            Messages.Clear();
            AudioMessages.Clear();
            DisplayContent.Clear();
            Transcript = string.Empty;
            MessageText = string.Empty;
        }

        private async Task UpdatePropertiesAsync(params string[] propertyNames)
        {
            if (propertyNames.Length == 0)
            {
                // Update all relevant
                propertyNames = new[]
                {
                    nameof(BackgroundModeEnabled),
                    nameof(BackgroundModeSummary),
                    nameof(CanConnect),
                    nameof(CanDisconnect),
                    nameof(CanSendMessage),
                    nameof(CanEditSessionConfiguration),
                    nameof(ConnectionStatus),
                    nameof(IsSessionActive),
                    nameof(ShowShellVoiceDock),
                    nameof(ShellStatusText),
                    nameof(Transcript),
                    nameof(TranscriptPreview),
                    nameof(Platform),
                    nameof(RealtimeProviders),
                    nameof(RealtimeVoices),
                    nameof(SelectedRealtimeProvider),
                    nameof(SelectedRealtimeVoice),
                    nameof(SelectedRealtimeModel),
                    nameof(MessageText),
                    nameof(SessionInstructions),
                    nameof(CombinedMessagesText),
                    nameof(CombinedAudioMessagesText),
                };
            }

            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                foreach (var name in propertyNames)
                {
                    OnPropertyChanged(name);
                }

                StartSessionCommand.NotifyCanExecuteChanged();
                EndSessionCommand.NotifyCanExecuteChanged();
                SendMessageCommand.NotifyCanExecuteChanged();
                CopyMessagesCommand.NotifyCanExecuteChanged();
                CopyTranscriptCommand.NotifyCanExecuteChanged();
                CopyAudioMessagesCommand.NotifyCanExecuteChanged();
            });
        }

        private bool SetVoiceProperty<T>(ref T storage, T value, [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
        {
            if (Equals(storage, value))
                return false;

            storage = value;

            if (propertyName == null)
            {
                return true;
            }

            _ = UpdatePropertiesAsync(propertyName);

            if (propertyName == nameof(MessageText))
            {
                _ = UpdatePropertiesAsync(nameof(CanSendMessage));
            }
            else if (propertyName == nameof(SelectedVoiceModel))
            {
                _ = UpdatePropertiesAsync(nameof(ShowRealtimeDetails), nameof(ModelGuidance));
            }
            else if (propertyName == nameof(SessionInstructions))
            {
                _ = UpdatePropertiesAsync(nameof(CallInstructionsSummary));
            }
            else if (propertyName == nameof(ConnectionStatus))
            {
                _ = UpdatePropertiesAsync(nameof(CanConnect), nameof(CanDisconnect), nameof(CanSendMessage), nameof(CanEditSessionConfiguration), nameof(IsSessionActive), nameof(ShowShellVoiceDock), nameof(ShellStatusText), nameof(TranscriptPreview));
            }
            else if (propertyName == nameof(Platform))
            {
                _ = UpdatePropertiesAsync(nameof(ShellStatusText));
            }
            else if (propertyName == nameof(Transcript))
            {
                _ = UpdatePropertiesAsync(nameof(TranscriptPreview));
            }
            else if (propertyName == nameof(BackgroundModeEnabled))
            {
                _ = UpdatePropertiesAsync(nameof(BackgroundModeSummary), nameof(ShowShellVoiceDock));
            }

            return true;
        }
    }
}
