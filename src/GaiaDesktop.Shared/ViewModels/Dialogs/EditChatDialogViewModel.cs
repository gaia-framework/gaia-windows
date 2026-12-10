using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Dto.Conversations;
using GaiaDesktop.Shared.Services.Assistants;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.Services.Models;
using Gaia.Sdk.Projects;

namespace GaiaDesktop.Shared.ViewModels.Dialogs
{
    public class EditChatDialogViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        private string _assistantId = string.Empty;
        private string _assistantName = string.Empty;
        private ConversationDto? _currentChat;
        private bool _inheritedDelegationEnabled;
        private bool _isLoadingAssistant;
        private bool _inheritanceResolved;

        private readonly IModelManagerService _modelManagerService;
        private readonly IConversationService _conversationService;
        private readonly IAssistantService _assistantService;

        public EditChatDialogViewModel(
            IModelManagerService modelManagerService,
            IConversationService conversationService,
            IAssistantService assistantService)
        {
            _modelManagerService = modelManagerService;
            _conversationService = conversationService;
            _assistantService = assistantService;

            Models = new ObservableCollection<string>();
            RetryDelegationCommand = new AsyncRelayCommand(LoadAssistantNameAsync, () => !_isLoadingAssistant);
        }

        public async Task RefreshModelsAsync()
        {
            var currentChat = CurrentChat;
            if (currentChat == null)
            {
                return;
            }

            var currentChatModel = currentChat.Model;
            var newModels = await _modelManagerService.FetchModelsFromApi();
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
        }

        public ConversationDto? CurrentChat
        {
            get => _currentChat;
            set
            {
                SetProperty(ref _currentChat, value);
                OnPropertyChanged(nameof(Fresh));
                OnPropertyChanged(nameof(HasProject));
                ProjectName = HasProject ? "Loading project name…" : string.Empty;
                _inheritedDelegationEnabled = false;
                _inheritanceResolved = false;
                OnPropertyChanged(nameof(DelegationEnabled));
                _ = LoadAssistantNameAsync();
            }
        }
        public bool Fresh
        {
            get => CurrentChat?.Fresh == true;
            set { if (CurrentChat is not null && (CurrentChat.Fresh == true) != value) { CurrentChat.Fresh = value; CurrentChat.FreshChanged = true; } OnPropertyChanged(); }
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

        public bool DelegationEnabled
        {
            get => CurrentChat?.Delegation?.Enabled ?? _inheritedDelegationEnabled;
            set
            {
                if (CurrentChat == null) return;
                CurrentChat.Delegation = new() { Enabled = value };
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
