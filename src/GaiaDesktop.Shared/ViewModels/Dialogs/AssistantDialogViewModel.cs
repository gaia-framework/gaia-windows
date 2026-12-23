using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GaiaDesktop.Shared.Events;
using Gaia.Sdk.Contracts.Models.Assistants;
using GaiaDesktop.Shared.Services.Assistants;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Models;
using GaiaDesktop.Shared.Services.Tools;
using GaiaDesktop.Shared.ViewModels.Assistants;
using System.Collections.ObjectModel;

namespace GaiaDesktop.Shared.ViewModels.Dialogs
{
    public sealed class AssistantDialogViewModel : ObservableObject
    {
        private readonly IAssistantService _assistantService;
        private readonly IEventAggregator _eventAggregator;
        private readonly IModelManagerService _modelManagerService;
        private string _name = string.Empty;
        private bool _delegationEnabled;
        public GaiaDesktop.Shared.ViewModels.Subagents.AgentTeamSettingsViewModel TeamSettings { get; } = new();

        public bool DelegationEnabled { get => _delegationEnabled; set => SetProperty(ref _delegationEnabled, value); }
        private string _description = string.Empty;
        private string _instructions = string.Empty;
        private ObservableCollection<string> _models = [];
        private string _selectedModel = string.Empty;
        private string _errorMessage = string.Empty;
        private string _modelErrorMessage = string.Empty;
        private bool _isLoadingModels;
        private bool _isSaving;

        public AssistantDialogViewModel(
            IAssistantService assistantService,
            IEventAggregator eventAggregator,
            IModelManagerService modelManagerService,
            IToolService toolService,
            ILoggerService loggerService)
        {
            _assistantService = assistantService ?? throw new ArgumentNullException(nameof(assistantService));
            _eventAggregator = eventAggregator ?? throw new ArgumentNullException(nameof(eventAggregator));
            _modelManagerService = modelManagerService ?? throw new ArgumentNullException(nameof(modelManagerService));
            ToolSelection = new AssistantToolSelectionViewModel(toolService, loggerService);
            RetryModelsCommand = new AsyncRelayCommand(RefreshModelsAsync);
        }

        public IAsyncRelayCommand RetryModelsCommand { get; }

        public string Name
        {
            get => _name;
            set
            {
                if (SetProperty(ref _name, value ?? string.Empty))
                {
                    OnPropertyChanged(nameof(CanSave));
                }
            }
        }

        public string Description
        {
            get => _description;
            set => SetProperty(ref _description, value ?? string.Empty);
        }

        public string Instructions
        {
            get => _instructions;
            set
            {
                if (SetProperty(ref _instructions, value ?? string.Empty))
                {
                    OnPropertyChanged(nameof(CanSave));
                }
            }
        }

        public ObservableCollection<string> Models
        {
            get => _models;
            private set => SetProperty(ref _models, value);
        }

        public string SelectedModel
        {
            get => _selectedModel;
            set
            {
                if (SetProperty(ref _selectedModel, value ?? string.Empty))
                {
                    OnPropertyChanged(nameof(CanSave));
                }
            }
        }

        public string ErrorMessage
        {
            get => _errorMessage;
            private set
            {
                if (SetProperty(ref _errorMessage, value))
                {
                    OnPropertyChanged(nameof(HasError));
                }
            }
        }

        public bool IsSaving
        {
            get => _isSaving;
            private set
            {
                if (SetProperty(ref _isSaving, value))
                {
                    OnPropertyChanged(nameof(CanSave));
                }
            }
        }

        public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

        public string ModelErrorMessage
        {
            get => _modelErrorMessage;
            private set
            {
                if (SetProperty(ref _modelErrorMessage, value))
                {
                    OnPropertyChanged(nameof(HasModelError));
                }
            }
        }

        public bool IsLoadingModels
        {
            get => _isLoadingModels;
            private set
            {
                if (SetProperty(ref _isLoadingModels, value))
                {
                    OnPropertyChanged(nameof(CanSave));
                }
            }
        }

        public bool HasModelError => !string.IsNullOrWhiteSpace(ModelErrorMessage);

        public bool CanSave => !IsSaving
            && !IsLoadingModels
            && !string.IsNullOrWhiteSpace(Name)
            && !string.IsNullOrWhiteSpace(SelectedModel)
            && !string.IsNullOrWhiteSpace(Instructions);

        public AssistantToolSelectionViewModel ToolSelection { get; }

        public async Task InitializeAsync()
        {
            var toolsTask = ToolSelection.LoadAsync([]);
            var modelsTask = RefreshModelsAsync();
            await Task.WhenAll(toolsTask, modelsTask);
        }

        public async Task<bool> CreateAssistantAsync()
        {
            if (!CanSave)
            {
                ErrorMessage = "Enter a name, choose a model, and provide instructions.";
                return false;
            }

            IsSaving = true;
            ErrorMessage = string.Empty;
            try
            {
                var created = await _assistantService.CreateAssistantAsync(new CreateAssistantParams
                {
                    Name = Name.Trim(),
                    Description = Description.Trim(),
                    Model = SelectedModel,
                    Instructions = Instructions,
                    Tools = ToolSelection.GetSelectedTools(),
                    Delegation = TeamSettings.Build(DelegationEnabled),
                });

                if (created == null)
                {
                    ErrorMessage = "GAIA could not create the assistant. Check your connection and try again.";
                    return false;
                }

                _eventAggregator.PublishNewAssistantCreated(new AssistantCreatedEvent { Assistant = created });
                return true;
            }
            catch (Exception ex)
            {
                ErrorMessage = $"Could not create the assistant: {ex.Message}";
                return false;
            }
            finally
            {
                IsSaving = false;
            }
        }

        public async Task RefreshModelsAsync()
        {
            IsLoadingModels = true;
            ModelErrorMessage = string.Empty;
            try
            {
                var models = await _modelManagerService.FetchModelsFromApi();
                Models = new ObservableCollection<string>(
                    models.Where(model => !string.IsNullOrWhiteSpace(model)).Distinct(StringComparer.Ordinal));

                if (Models.Contains(_modelManagerService.DefaultModel))
                {
                    SelectedModel = _modelManagerService.DefaultModel;
                }
                else
                {
                    SelectedModel = Models.FirstOrDefault() ?? string.Empty;
                }

                if (Models.Count == 0)
                {
                    ModelErrorMessage = "Models are unavailable. Check your connection and try again.";
                }
            }
            finally
            {
                IsLoadingModels = false;
            }
        }
    }
}
