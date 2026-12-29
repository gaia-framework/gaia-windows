using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Dto.Conversations;
using GaiaDesktop.Shared.Services.Assistants;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.Services.Models;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.Models.Dialogs;
using Gaia.Sdk.Contracts.Models.Model;
using Gaia.Sdk.Projects;

namespace GaiaDesktop.Shared.ViewModels.Dialogs
{
    public class EditChatDialogViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        private const string ServerMode = "server";

        private string _assistantId = string.Empty;
        private string _assistantName = string.Empty;
        private ConversationDto? _currentChat;
        private bool _inheritedDelegationEnabled;
        private bool _isLoadingAssistant;
        private bool _inheritanceResolved;

        private readonly IModelManagerService _modelManagerService;
        private readonly IConversationService _conversationService;
        private readonly IAssistantService _assistantService;
        private readonly ChatComposerDraftSession? _drafts;
        private readonly int _session;
        private bool _fastMode;
        private bool _hostedVideo;

        public EditChatDialogViewModel(
            IModelManagerService modelManagerService,
            IConversationService conversationService,
            IAssistantService assistantService,
            ChatComposerDraftSession? drafts = null)
        {
            _modelManagerService = modelManagerService;
            _conversationService = conversationService;
            _assistantService = assistantService;
            _drafts = drafts;
            _session = drafts?.SessionVersion ?? 0;

            Models = new ObservableCollection<string>();
            TeamSettings.Changed += () =>
            {
                if (CurrentChat != null && CanEditDelegation) CurrentChat.Delegation = TeamSettings.Build(DelegationEnabled);
            };
            RetryDelegationCommand = new AsyncRelayCommand(LoadAssistantNameAsync, () => !_isLoadingAssistant);
        }

        public async Task RefreshModelsAsync()
        {
            var currentChat = CurrentChat;
            if (currentChat == null)
            {
                return;
            }

            var initialModel = currentChat.Model;
            var fastMode = FastMode;
            var hostedVideo = HostedVideo;
            var newModels = await _modelManagerService.FetchModelsFromApi();
            if (!ReferenceEquals(currentChat, CurrentChat)) return;

            var currentChatModel = currentChat.Model;
            var editedFastMode = FastMode;
            var editedHosting = HostedVideo;
            Models.Clear();
            foreach (var model in newModels)
            {
                Models.Add(model);
            }

            if (!string.IsNullOrWhiteSpace(currentChatModel) && !Models.Contains(currentChatModel))
            {
                Models.Insert(0, currentChatModel);
            }

            currentChat.Model = currentChatModel;
            OnPropertyChanged(nameof(CurrentChat));
            LoadModelOptions();

            // Refresh can finish after the user has changed a setting on the open dialog.
            if (currentChatModel != initialModel) return;
            if (SupportsFastMode && fastMode != editedFastMode) FastMode = editedFastMode;
            if (CanChooseVideoExecution && hostedVideo != editedHosting) HostedVideo = editedHosting;
        }

        public string? SelectedModel
        {
            get => CurrentChat?.Model;
            set
            {
                if (CurrentChat == null || string.IsNullOrWhiteSpace(value) || value == CurrentChat.Model) return;
                CurrentChat.Model = value;
                LoadModelOptions();
            }
        }

        private ModelInfo? Model => _drafts != null && SelectedModel is { } id ? _modelManagerService.FindModel(id) : null;

        public bool SupportsFastMode => Model?.SupportsFastMode == true;

        public bool CanChooseVideoExecution => Model?.VideoUnderstanding?.AllowedExecutionModes is { } modes
            && modes.Contains("client") && modes.Contains(ServerMode);

        public bool FastMode
        {
            get => _fastMode;
            set => SetProperty(ref _fastMode, value);
        }

        public bool HostedVideo
        {
            get => _hostedVideo;
            set => SetProperty(ref _hostedVideo, value);
        }

        private void LoadModelOptions()
        {
            OnPropertyChanged(nameof(SelectedModel));
            OnPropertyChanged(nameof(SupportsFastMode));
            OnPropertyChanged(nameof(CanChooseVideoExecution));

            FastMode = SupportsFastMode && _drafts?.UsesFastMode(SelectedModel!) == true;
            HostedVideo = CanChooseVideoExecution
                && (_drafts?.GetVideoExecution(SelectedModel!) ?? Model?.VideoUnderstanding?.DefaultExecutionMode) == ServerMode;
        }

        public ChatSettingsResult? GetResult()
        {
            if (CurrentChat == null) return null;
            var model = SelectedModel;
            if (_drafts == null || string.IsNullOrWhiteSpace(model)) return new(CurrentChat);

            bool? fastMode = SupportsFastMode && FastMode != _drafts.UsesFastMode(model) ? FastMode : null;
            var execution = _drafts.GetVideoExecution(model) ?? Model?.VideoUnderstanding?.DefaultExecutionMode;
            string? choice;
            if (CanChooseVideoExecution && HostedVideo != (execution == ServerMode))
            {
                if (HostedVideo)
                    choice = ServerMode;
                else
                    choice = "client";
            }
            else
                choice = null;

            if (fastMode == null && choice == null) return new(CurrentChat);

            return new(CurrentChat, () => _drafts.ApplyModelOptions(_session, model, fastMode, choice));
        }

        public ConversationDto? CurrentChat
        {
            get => _currentChat;
            set
            {
                defaultFresh = null;
                draftSupportsWorkUpdates = false;
                SetProperty(ref _currentChat, value);
                LoadModelOptions();
                OnPropertyChanged(nameof(Fresh));
                OnPropertyChanged(nameof(SupportsWorkUpdates));
                OnPropertyChanged(nameof(CanChooseWorkUpdates));
                OnPropertyChanged(nameof(WorkUpdatesIndex));
                OnPropertyChanged(nameof(HasProject));
                ProjectName = HasProject ? "Loading project name…" : string.Empty;
                TeamSettings.RestoreForChat(value?.Delegation, value?.ProjectId);
                _inheritedDelegationEnabled = false;
                _inheritanceResolved = false;
                OnPropertyChanged(nameof(DelegationEnabled));
                _ = LoadAssistantNameAsync();
            }
        }
        private bool? defaultFresh;
        private bool draftSupportsWorkUpdates;

        public async Task LoadDraftDefaultsAsync(Gaia.Sdk.Memories.IMemoriesClient memory)
        {
            var draft = CurrentChat;
            if (draft == null || !string.IsNullOrWhiteSpace(draft.Id))
                return;

            try
            {
                var defaults = await memory.GetChatDefaultAsync();
                if (!ReferenceEquals(draft, CurrentChat))
                    return;

                defaultFresh = defaults.Fresh;
                draftSupportsWorkUpdates = defaults.WorkUpdatesSupported == true;
                OnPropertyChanged(nameof(Fresh));
                OnPropertyChanged(nameof(SupportsWorkUpdates));
                OnPropertyChanged(nameof(CanChooseWorkUpdates));
            }
            catch (Exception)
            {
                // Keep the inherited settings if the account default is unavailable.
            }
        }

        public bool Fresh
        {
            get => CurrentChat?.Fresh ?? defaultFresh ?? false;
            set
            {
                if (CurrentChat is not null && Fresh != value)
                {
                    CurrentChat.Fresh = value;
                    CurrentChat.FreshChanged = true;
                }

                OnPropertyChanged();
                OnPropertyChanged(nameof(CanChooseWorkUpdates));
            }
        }

        public bool SupportsWorkUpdates => draftSupportsWorkUpdates || CurrentChat?.WorkUpdates is "inherit" or "on_request";

        public bool CanChooseWorkUpdates => SupportsWorkUpdates && (CurrentChat?.Fresh ?? defaultFresh) == false;

        public int WorkUpdatesIndex
        {
            get => CurrentChat?.WorkUpdates == "on_request" ? 1 : 0;
            set
            {
                if (!CanChooseWorkUpdates || value is not (0 or 1) || value == WorkUpdatesIndex)
                    return;

                CurrentChat!.WorkUpdates = value == 1 ? "on_request" : "inherit";
                CurrentChat.WorkUpdatesChanged = true;
                OnPropertyChanged();
            }
        }
        public bool HasProject => !string.IsNullOrWhiteSpace(CurrentChat?.ProjectId);
        private string _projectName = string.Empty;
        public string ProjectName
        {
            get => _projectName;
            private set => SetProperty(ref _projectName, value);
        }

        public async Task LoadProjectNameAsync(ProjectsClient client)
        {
            var id = CurrentChat?.ProjectId;
            if (string.IsNullOrWhiteSpace(id)) return;
            string? name = null;
            try
            {
                var projects = await client.ListAsync(default);
                name = projects.FirstOrDefault(p => p.Id == id)?.Name;
            }
            catch (Exception)
            {
                // Editing the conversation remains available if its project cannot be read.
            }
            if (CurrentChat?.ProjectId == id)
                ProjectName = name ?? "Project name unavailable";
        }

        public GaiaDesktop.Shared.ViewModels.Subagents.AgentTeamSettingsViewModel TeamSettings { get; } = new();

        public bool DelegationEnabled
        {
            get => CurrentChat?.Delegation?.Enabled ?? _inheritedDelegationEnabled;
            set
            {
                if (CurrentChat == null) return;
                CurrentChat.Delegation = TeamSettings.Build(value);
                OnPropertyChanged();
                NotifyDelegationAvailability();
            }
        }

        public bool CanEditDelegation => !_isLoadingAssistant && (CurrentChat?.Delegation != null || !IsAssistantConversation || _inheritanceResolved);
        public bool IsDelegationUnavailable => !_isLoadingAssistant && IsAssistantConversation && CurrentChat?.Delegation == null && !_inheritanceResolved;
        public IAsyncRelayCommand RetryDelegationCommand { get; }

        private void NotifyDelegationAvailability()
        {
            OnPropertyChanged(nameof(CanEditDelegation));
            OnPropertyChanged(nameof(IsDelegationUnavailable));
            RetryDelegationCommand.NotifyCanExecuteChanged();
        }

        public ObservableCollection<string> Models { get; set; }

        public string? AssistantId
        {
            get => _assistantId;
            set => SetProperty(ref _assistantId, value ?? string.Empty);
        }

        public string AssistantName
        {
            get => _assistantName;
            set => SetProperty(ref _assistantName, value);
        }

        public bool IsAssistantConversation
        {
            get => !string.IsNullOrWhiteSpace(CurrentChat?.AssistantId);
        }

        private async Task LoadAssistantNameAsync()
        {
            var chat = CurrentChat;
            var assistantId = chat?.AssistantId;
            AssistantId = assistantId;
            OnPropertyChanged(nameof(IsAssistantConversation));
            if (string.IsNullOrWhiteSpace(assistantId))
            {
                AssistantName = string.Empty;
                _isLoadingAssistant = false;
                NotifyDelegationAvailability();
                return;
            }

            _isLoadingAssistant = true;
            NotifyDelegationAvailability();
            try
            {
                var assistants = await _assistantService.GetAssistantsAsync();
                if (!ReferenceEquals(chat, CurrentChat)) return;
                var assistant = assistants.FirstOrDefault(candidate => candidate.Id == assistantId);
                AssistantName = assistant?.Name ?? "Unavailable assistant";
                _inheritanceResolved = assistant != null;
                _inheritedDelegationEnabled = assistant?.Delegation?.Enabled == true;
                if (chat?.Delegation == null) TeamSettings.Restore(assistant?.Delegation);
                OnPropertyChanged(nameof(DelegationEnabled));
            }
            catch
            {
                if (ReferenceEquals(chat, CurrentChat)) AssistantName = "Unavailable assistant";
            }
            finally
            {
                if (ReferenceEquals(chat, CurrentChat)) { _isLoadingAssistant = false; NotifyDelegationAvailability(); }
            }
        }

        public async Task LoadConversationAsync(string conversationId)
        {
            var fullConversation = await _conversationService.GetConversationByIdAsync(conversationId);
            if (fullConversation == null)
            {
                throw new InvalidOperationException("The conversation could not be loaded.");
            }

            CurrentChat = ConversationDto.FromConversation(fullConversation);
        }
    }
}
