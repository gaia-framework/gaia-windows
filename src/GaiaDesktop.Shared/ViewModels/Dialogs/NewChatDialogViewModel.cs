using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using System.ComponentModel.DataAnnotations;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Conversations;
using GaiaDesktop.Shared.Enums;
using Gaia.Sdk.Contracts.Resources;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Conversations;
using Gaia.Sdk.Contracts.Models.Conversations;
using GaiaDesktop.Shared.Models.Prompts;
using GaiaDesktop.Shared.Services.Models;
using GaiaDesktop.Shared.Services.Assistants;
using GaiaDesktop.Shared.Services.Prompts;
using Gaia.Sdk.Projects;

namespace GaiaDesktop.Shared.ViewModels.Dialogs
{
    public sealed record ChatProjectOption(string? Id, string Name);

    public class NewChatDialogViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        private readonly IInAppNotificationService _appNotificationService;
        private readonly INavigationService _navigationService;
        private readonly IModelManagerService _modelManagerService;
        private readonly IConversationService _conversationService;
        private readonly IAssistantService _assistantService;
        private readonly IDefaultPromptResolver _defaultPromptResolver;

        private string _title = string.Empty;
        private string _model = string.Empty;
        private string _instructions = string.Empty;
        private string _conversationType = string.Empty;
        private ObservableCollection<string> _models = [];
        private string? _selectedModel;

        private ObservableCollection<AssistantViewModel> _assistants = [];
        private AssistantViewModel? _selectedAssistant;

        public NewChatDialogViewModel(
            IInAppNotificationService appNotificationService,
            INavigationService navigationService,
            IModelManagerService modelManagerService,
            IConversationService conversationService,
            IAssistantService assistantService,
            IDefaultPromptResolver defaultPromptResolver)
        {
            _appNotificationService = appNotificationService;
            _navigationService = navigationService;
            _modelManagerService = modelManagerService;
            _conversationService = conversationService;
            _assistantService = assistantService;
            _defaultPromptResolver = defaultPromptResolver;

            _assistants = new ObservableCollection<AssistantViewModel>();

            ConversationType = "Standard";
            Models = new ObservableCollection<string>();

            LoadedCommand = new AsyncRelayCommand(LoadAssistants);
            _modelManagerService = modelManagerService;
        }

        private string _createError = string.Empty;
        public string CreateError
        {
            get => _createError;
            private set { if (SetProperty(ref _createError, value)) OnPropertyChanged(nameof(HasCreateError)); }
        }
        public bool HasCreateError => !string.IsNullOrEmpty(CreateError);
        public ICommand LoadedCommand { get; private set; }

        private bool _delegationEnabled;
        private int memoryModeIndex;
        private bool freshDefault;

        public int MemoryModeIndex
        {
            get => memoryModeIndex;
            set
            {
                if (SetProperty(ref memoryModeIndex, value))
                {
                    OnPropertyChanged(nameof(CanChooseWorkUpdates));
                    OnPropertyChanged(nameof(WorkUpdatesHelp));
                }
            }
        }

        public bool SupportsWorkUpdates { get; private set; }

        public bool CanChooseWorkUpdates => SupportsWorkUpdates &&
            (MemoryModeIndex == 2 || (MemoryModeIndex == 0 && !freshDefault));

        public string WorkUpdatesHelp => MemoryModeIndex switch
        {
            0 when freshDefault => "Your account starts Fresh chats by default. Choose “Use memory” to allow work updates.",
            1 => "Fresh chats skip work updates, recall and background learning.",
            _ => "“Only when I ask” pauses automatic work updates and keeps your memory settings."
        };

        public int WorkUpdatesIndex { get; set; }

        public async Task LoadChatDefaultAsync(Gaia.Sdk.Memories.IMemoriesClient memory)
        {
            try
            {
                var settings = await memory.GetChatDefaultAsync();
                freshDefault = settings.Fresh;
                SupportsWorkUpdates = settings.WorkUpdatesSupported == true;
            }
            catch (Exception)
            {
                // Creating a chat must still work if the server cannot report this capability.
                SupportsWorkUpdates = false;
            }

            OnPropertyChanged(nameof(SupportsWorkUpdates));
            OnPropertyChanged(nameof(CanChooseWorkUpdates));
            OnPropertyChanged(nameof(WorkUpdatesHelp));
        }

        public GaiaDesktop.Shared.ViewModels.Subagents.AgentTeamSettingsViewModel TeamSettings { get; } = new();

        public bool DelegationEnabled { get => _delegationEnabled; set => SetProperty(ref _delegationEnabled, value); }

        private static readonly ChatProjectOption NoProject = new(null, "No project");
        public ObservableCollection<ChatProjectOption> Projects { get; } = [NoProject];
        private ChatProjectOption? _selectedProject = NoProject;
        public ChatProjectOption? SelectedProject
        {
            get => _selectedProject;
            set => SetProperty(ref _selectedProject, value);
        }

        private string _projectStatus = string.Empty;
        public string ProjectStatus
        {
            get => _projectStatus;
            private set => SetProperty(ref _projectStatus, value);
        }

        public async Task LoadProjectsAsync(ProjectsClient client)
        {
            try
            {
                var projects = await client.ListAsync(default);
                foreach (var project in projects.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
                    Projects.Add(new(project.Id, project.Name));
            }
            catch (Exception)
            {
                ProjectStatus = "Projects could not be loaded. You can still create a standalone chat.";
            }
        }

        public string Title
        {
            get => _title;
            set => SetProperty(ref _title, value);
        }

        public string Model
        {
            get => _model;
            set => SetProperty(ref _model, value);
        }

        public string Instructions
        {
            get => _instructions;
            set => SetProperty(ref _instructions, value);
        }

        public string ConversationType
        {
            get => _conversationType;
            set
            {
                SetProperty(ref _conversationType, value);
                OnPropertyChanged(nameof(IsStandardConversation));
                if (IsStandardConversation)
                {
                    SelectedAssistant = null;
                }
                else
                {
                    SelectedModel = null;
                }
            }
        }

        public bool IsStandardConversation
        {
            get => _conversationType == "Standard";
        }

        public string? SelectedModel
        {
            get => _selectedModel;
            set => SetProperty(ref _selectedModel, value);
        }

        public AssistantViewModel? SelectedAssistant
        {
            get => _selectedAssistant;
            set => SetProperty(ref _selectedAssistant, value);
        }

        public ObservableCollection<string> Models
        {
            get => _models;
            set => SetProperty(ref _models, value);
        }

        public ObservableCollection<AssistantViewModel> Assistants
        {
            get => _assistants;
            set => SetProperty(ref _assistants, value);
        }

        public async Task LoadAssistants()
        {
            try
            {
                var assistants = await _assistantService.GetAssistantsAsync();
                Assistants = new ObservableCollection<AssistantViewModel>(
                    assistants.Select(assistant => new AssistantViewModel(assistant)));
            }
            catch (Exception error)
            {
                _appNotificationService.Display($"Failed to load assistants: {error.Message}");
            }
        }

        public async Task<bool> CreateChat()
        {
            CreateError = string.Empty;
            try
            {
                ValidateInput();

                string instructions = Instructions;
                if (string.IsNullOrWhiteSpace(instructions))
                {
                    instructions = await ResolveDefaultInstructionsAsync();
                }

                var newConversation = await _conversationService.CreateConversationAsync(new CreateConversationParams
                {
                    Title = Title,
                    ProjectId = SelectedProject?.Id,
                    Model = SelectedModel,
                    Instructions = instructions,
                    Fresh = MemoryModeIndex == 0 ? null : MemoryModeIndex == 1,
                    WorkUpdates = CanChooseWorkUpdates && WorkUpdatesIndex == 1 ? "on_request" : null,
                    Delegation = IsStandardConversation ? TeamSettings.Build(DelegationEnabled) : null,
                    AssistantId = SelectedAssistant?.Id
                });

                if (newConversation == null)
                {
                    throw new InvalidOperationException("GAIA did not return the newly created conversation.");
                }

                var conversationDto = ConversationDto.FromConversation(newConversation);
                // Preserve the resolved draft instructions when the create response omits them.
                conversationDto.Instructions = instructions;

                _appNotificationService.Display($"Created chat successfully");

                _navigationService.NavigateTo(NavigationPageKeys.ChatPage, conversationDto);
                return true;

            }
            catch (Exception ex)
            {
                CreateError = $"Could not create chat. {ex.Message}";
                return false;
            }
        }

        private async Task<string> ResolveDefaultInstructionsAsync()
        {
            DefaultPromptResolution resolution = await _defaultPromptResolver.ResolveAsync();
            switch (resolution.Status)
            {
                case DefaultPromptResolutionStatus.Resolved:
                    return resolution.Instructions ?? string.Empty;
                case DefaultPromptResolutionStatus.MissingVariables:
                    _appNotificationService.Display(
                        "Your default instructions need variable values. Configure them in Settings; this chat will use GAIA's normal instructions.");
                    break;
                case DefaultPromptResolutionStatus.Deleted:
                    _appNotificationService.Display(
                        "The saved default prompt was deleted. Its local default configuration was cleared.");
                    break;
                case DefaultPromptResolutionStatus.Unavailable:
                    _appNotificationService.Display(
                        "Default instructions could not be loaded. This chat will use GAIA's normal instructions; try again later.");
                    break;
                case DefaultPromptResolutionStatus.None:
                default:
                    break;
            }

            return string.Empty;
        }

        private void ValidateInput()
        {
            if (string.IsNullOrEmpty(Title))
            {
                throw new ValidationException("Please enter a chat title");
            }

            if (string.IsNullOrEmpty(SelectedModel) && IsStandardConversation)
            {
                throw new ValidationException("Please select a model for the chat");
            }

            if (ConversationType == "Assistant" && SelectedAssistant == null)
            {
                throw new ValidationException("Please select an assistant for chat type 'Assistant'");
            }

            if (ConversationType == "Assistant" && SelectedModel == "gpt-4-vision-preview")
            {
                throw new ValidationException("Vision model not supported in OpenAI assistant conversations");
            }
        }

        public async Task RefreshModelsAsync()
        {
            string? currentChatModel = SelectedModel;
            await _modelManagerService.RefreshDynamicModelsAsync();
            var models = await _modelManagerService.FetchModelsFromApi();

            ObservableCollection<string> newModels = new ObservableCollection<string>(models);
            Models.Clear();
            
            foreach (string model in newModels)
            {
                Models.Add(model);
            }

            if (currentChatModel != null && Models.Contains(currentChatModel))
            {
                SelectedModel = currentChatModel;
            }
            else if (Models.Contains(_modelManagerService.DefaultModel))
            {
                SelectedModel = _modelManagerService.DefaultModel;
            }
            else
            {
                SelectedModel = Models.FirstOrDefault();
            }

            OnPropertyChanged(nameof(SelectedModel));
        }
    }
}
