using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Models.Assistants;
using GaiaDesktop.Shared.Services.Assistants;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Models;
using GaiaDesktop.Shared.Services.Tools;
using GaiaDesktop.Shared.ViewModels.Assistants;
using System.Collections.ObjectModel;

namespace GaiaDesktop.Shared.ViewModels.Dialogs
{
    public sealed class EditAssistantDialogViewModel : ObservableObject
    {
        private readonly IAssistantService _assistantService;
        private readonly IModelManagerService _modelManagerService;
        private Assistant? _currentAssistant;
        private string _name = string.Empty;
        private bool _delegationEnabled;
        public GaiaDesktop.Shared.ViewModels.Subagents.AgentTeamSettingsViewModel TeamSettings { get; } = new();

        public bool DelegationEnabled { get => _delegationEnabled; set => SetProperty(ref _delegationEnabled, value); }
        private string _description = string.Empty;
        private string _selectedModel = string.Empty;
        private string _instructions = string.Empty;
        private string _errorMessage = string.Empty;
        private string _modelErrorMessage = string.Empty;
        private bool _isLoadingModels;
        private bool _isSaving;
        private Task? _catalogLoadTask;

        public EditAssistantDialogViewModel(
            IAssistantService assistantService,
            IModelManagerService modelManagerService,
            IToolService toolService,
            ILoggerService loggerService)
        {
            _assistantService = assistantService ?? throw new ArgumentNullException(nameof(assistantService));
            _modelManagerService = modelManagerService ?? throw new ArgumentNullException(nameof(modelManagerService));
            ToolSelection = new AssistantToolSelectionViewModel(toolService, loggerService);
            RetryModelsCommand = new AsyncRelayCommand(RefreshModelsAsync);
        }

        public IAsyncRelayCommand RetryModelsCommand { get; }

        public Assistant? CurrentAssistant
        {
            get => _currentAssistant;
            private set
            {
                if (SetProperty(ref _currentAssistant, value))
                {
                    OnPropertyChanged(nameof(CanSave));
                }
            }
        }

        public ObservableCollection<string> Models { get; } = [];

        public AssistantToolSelectionViewModel ToolSelection { get; }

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
            private set => SetProperty(ref _isLoadingModels, value);
        }

        public bool HasModelError => !string.IsNullOrWhiteSpace(ModelErrorMessage);

        public bool CanSave => !IsSaving
            && CurrentAssistant != null
            && !string.IsNullOrWhiteSpace(Name)
            && !string.IsNullOrWhiteSpace(SelectedModel)
            && !string.IsNullOrWhiteSpace(Instructions);

        public void Prepare(Assistant assistant)
        {
            CurrentAssistant = assistant ?? throw new ArgumentNullException(nameof(assistant));
            Name = assistant.Name;
            DelegationEnabled = assistant.Delegation?.Enabled == true;
            TeamSettings.Restore(assistant.Delegation);
            Description = assistant.Description;
            Models.Clear();
            if (!string.IsNullOrWhiteSpace(assistant.Model))
            {
                Models.Add(assistant.Model);
            }
            SelectedModel = assistant.Model;
            Instructions = assistant.Instructions;
            _catalogLoadTask = null;
        }

        public Task LoadCatalogsAsync()
        {
            var assistant = CurrentAssistant
                ?? throw new InvalidOperationException("Prepare must be called before loading assistant catalogs.");

            if (_catalogLoadTask != null)
            {
                return _catalogLoadTask;
            }

            var toolsTask = ToolSelection.LoadAsync(assistant.Tools?.Select(tool => tool.Name) ?? []);
            var modelsTask = RefreshModelsAsync();
            _catalogLoadTask = Task.WhenAll(toolsTask, modelsTask);
            return _catalogLoadTask;
        }

        public async Task InitializeAsync(Assistant assistant)
        {
            Prepare(assistant);
            await LoadCatalogsAsync();
        }

        public async Task<bool> SaveAsync()
        {
            var assistant = CurrentAssistant;
            if (!CanSave || assistant == null)
            {
                ErrorMessage = "Enter a name, choose a model, and provide instructions.";
                return false;
            }

            IsSaving = true;
            ErrorMessage = string.Empty;
            try
            {
                var updated = await _assistantService.UpdateAssistantAsync(
                    assistant.Id,
                    new UpdateAssistantParams
                    {
                        Name = Name.Trim(),
                        Description = Description.Trim(),
                        Model = SelectedModel,
                        Instructions = Instructions,
                        Tools = ToolSelection.GetSelectedTools(),
                        Delegation = TeamSettings.Build(DelegationEnabled),
                    });

                if (updated == null)
                {
                    ErrorMessage = "GAIA could not update the assistant. Check your connection and try again.";
                    return false;
                }

                CurrentAssistant = updated;
                return true;
            }
            catch (Exception ex)
            {
                ErrorMessage = $"Could not update the assistant: {ex.Message}";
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
                var currentModel = SelectedModel;
                var models = await _modelManagerService.FetchModelsFromApi();
                var catalogModels = models
                    .Where(model => !string.IsNullOrWhiteSpace(model))
                    .Distinct(StringComparer.Ordinal)
                    .ToList();

                Models.Clear();
                foreach (var model in catalogModels)
                {
                    Models.Add(model);
                }

                if (!string.IsNullOrWhiteSpace(currentModel) && !Models.Contains(currentModel))
                {
                    Models.Insert(0, currentModel);
                }

                SelectedModel = currentModel ?? Models.FirstOrDefault() ?? string.Empty;

                if (catalogModels.Count == 0)
                {
                    ModelErrorMessage = "The current model is retained, but the model catalog is unavailable. Try again to load other choices.";
                }

                OnPropertyChanged(nameof(CurrentAssistant));
            }
            finally
            {
                IsLoadingModels = false;
            }
        }
    }
}
