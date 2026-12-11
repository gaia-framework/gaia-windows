using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Gaia.Sdk.Contracts.Dto;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Events;
using Gaia.Sdk.Contracts.Models.Assistants;
using GaiaDesktop.Shared.Models.Dialogs;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Assistants;

namespace GaiaDesktop.Shared.ViewModels.Pages
{
    public class AssistantsPageViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject, IDisposable
    {
        private readonly IInAppNotificationService _appNotificationService;
        private readonly IDialogService _dialogService;
        private readonly INavigationService _navigationService;
        private readonly IEventAggregator _eventAggregator;
        private readonly ILoggerService _loggerService;
        private readonly IAssistantService _assistantService;

        private ObservableCollection<AssistantViewModel> _assistants = [];

        private AssistantViewModel? _selectedAssistant;
        private ObservableCollection<AssistantViewModel> _selectedAssistants = [];
        private bool _isDisposed;
        private int _assistantListRevision;
        public AssistantsPageViewModel(
            IInAppNotificationService appNotificationService,
            IDialogService dialogService,
            INavigationService navigationService,
            IEventAggregator eventAggregator,
            ILoggerService loggerService,
            IAssistantService assistantService
            )
        {
            _appNotificationService = appNotificationService;
            _dialogService = dialogService;
            _navigationService = navigationService;
            _eventAggregator = eventAggregator;
            _loggerService = loggerService;
            _assistantService = assistantService;

            Assistants = new ObservableCollection<AssistantViewModel>();

            _eventAggregator.AssistantCreated += OnAssistantCreated;

            CreateAssistantCommand = new AsyncRelayCommand<Assistant>(CreateAssistant);
            LoadedCommand = new AsyncRelayCommand(LoadAssistants);
            ShowCreateAssistantDialogCommand = new AsyncRelayCommand(ShowCreateAssistantDialog);
            DeleteAssistantsCommand = new AsyncRelayCommand(DeleteAssistants);
            SelectAssistantCommand = new AsyncRelayCommand<AssistantViewModel>(SelectAssistant);
            DeleteAssistantCommand = new AsyncRelayCommand<AssistantViewModel>(DeleteAssistant);
            StartChatCommand = new AsyncRelayCommand<AssistantViewModel>(StartChat);
            EditAssistantCommand = new AsyncRelayCommand(UpdateAssistant);
            ShowAssistantHelpCommand = new AsyncRelayCommand(ShowAssistantHelp);
        }

        public ICommand CreateAssistantCommand { get; private set; }
        public ICommand LoadedCommand { get; private set; }
        public ICommand ShowCreateAssistantDialogCommand { get; private set; }
        public ICommand DeleteAssistantsCommand { get; private set; }
        public ICommand SelectAssistantCommand { get; private set; }
        public ICommand DeleteAssistantCommand { get; private set; }
        public ICommand StartChatCommand { get; private set; }
        public ICommand EditAssistantCommand { get; private set; }
        public ICommand ShowAssistantHelpCommand { get; private set; }

        public bool IsAssistantsEmpty => Assistants.Count == 0;

        public bool HasSelectedAssistant => SelectedAssistant is not null;

        public ObservableCollection<AssistantViewModel> Assistants
        {
            get => _assistants;
            set
            {
                SetProperty(ref _assistants, value);
                OnPropertyChanged(nameof(IsAssistantsEmpty));
            }
        }

        public AssistantViewModel? SelectedAssistant
        {
            get => _selectedAssistant;
            set
            {
                if (SetProperty(ref _selectedAssistant, value))
                {
                    OnPropertyChanged(nameof(HasSelectedAssistant));
                }
            }
        }

        public ObservableCollection<AssistantViewModel> SelectedAssistants
        {
            get => _selectedAssistants;
            set => SetProperty(ref _selectedAssistants, value);
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _eventAggregator.AssistantCreated -= OnAssistantCreated;
            GC.SuppressFinalize(this);
        }

        private async void OnAssistantCreated(object? sender, AssistantCreatedEvent e)
        {
            await CreateAssistant(e.Assistant);
        }

        public async Task LoadAssistants()
        {
            var revision = Interlocked.Increment(ref _assistantListRevision);
            try
            {
                var assistants = await _assistantService.GetAssistantsAsync();
                if (_isDisposed || revision != _assistantListRevision) return;
                var assistantViewModels = assistants.Select(assistant => new AssistantViewModel(assistant)).ToList();
                var selectedId = SelectedAssistant?.Id;
                Assistants = new ObservableCollection<AssistantViewModel>(assistantViewModels);
                SelectedAssistant = Assistants.FirstOrDefault(assistant => assistant.Id == selectedId);
            }
            catch (Exception ex)
            {
                if (!_isDisposed && revision == _assistantListRevision)
                    _appNotificationService.Display($"Failed to load assistants: {ex.Message}");
            }
        }

        public async Task CreateAssistant(Assistant? assistant)
        {
            if (!IsValid(assistant))
            {
                _appNotificationService.Display("Please insert valid assistant information");
                return;
            }

            ApplySavedAssistant(assistant!);
            await LoadAssistants();
            _appNotificationService.Display("Assistant saved successfully");
        }

        public async Task ShowCreateAssistantDialog()
        {
            await _dialogService.ShowCreateAssistantDialogAsync();
        }

        public async Task DeleteAssistants()
        {
            try
            {
                Assistants = new ObservableCollection<AssistantViewModel>();
                SelectedAssistant = null;
            }
            catch (Exception ex)
            {
                _loggerService.Error($"Failed to delete assistants: {ex.Message}");
                _appNotificationService.Display($"Failed to delete assistants: {ex.Message}");
            }
        }

        public async Task UpdateAssistant()
        {
            var selectedAssistant = SelectedAssistant;
            if (selectedAssistant == null)
            {
                _appNotificationService.Display("Please select an assistant to edit");
                return;
            }

            var updatedAssistant = await _dialogService.ShowEditAssistantDialogAsync(selectedAssistant.ToAssistant());
            if (updatedAssistant == null || _isDisposed)
            {
                return;
            }

            try
            {
                if (updatedAssistant.Id != selectedAssistant.Id)
                    throw new InvalidOperationException("The saved assistant did not match the edited assistant.");
                var listed = ApplySavedAssistant(updatedAssistant);
                if (!ReferenceEquals(listed, selectedAssistant)) selectedAssistant.UpdateFromAssistant(updatedAssistant);
                _appNotificationService.Display("Assistant updated successfully");
            }
            catch (Exception ex)
            {
                _loggerService.Error($"Failed to update assistant: {ex.Message}");

                _appNotificationService.Display($"Failed to update assistant: {ex.Message}");
            }
        }

        private static bool IsValid(Assistant? assistant)
        {
            if (assistant == null)
            {
                return false;
            }

            return true;
        }

        private AssistantViewModel ApplySavedAssistant(Assistant assistant)
        {
            Interlocked.Increment(ref _assistantListRevision);
            var listed = Assistants.FirstOrDefault(candidate => candidate.Id == assistant.Id);
            if (listed == null)
            {
                listed = new AssistantViewModel(assistant);
                Assistants.Add(listed);
                OnPropertyChanged(nameof(IsAssistantsEmpty));
            }
            else listed.UpdateFromAssistant(assistant);
            return listed;
        }

        public Task SelectAssistant(AssistantViewModel? assistant)
        {
            SelectedAssistant = assistant;
            return Task.CompletedTask;
        }

        public async Task DeleteAssistant(AssistantViewModel? assistant)
        {
            if (SelectedAssistant == null)
            {
                _appNotificationService.Display("Please select an assistant to delete");
                return;
            }

            var result = await _dialogService.ShowDeleteDialogAsync(new DeleteConfirmationRequest(
                "Delete assistant?",
                $"Delete '{SelectedAssistant.Name}'? This action cannot be undone."));
            if (result == false)
            {
                return;
            }

            try
            {
                var assistantToDelete = assistant ?? SelectedAssistant;
                await _assistantService.DeleteAssistantAsync(assistantToDelete.Id);

                Assistants.Remove(assistantToDelete);
                OnPropertyChanged(nameof(IsAssistantsEmpty));
                _appNotificationService.Display("Assistant deleted successfully");
            }
            catch (Exception ex)
            {
                _loggerService.Error($"Failed to delete assistant: {ex.Message}");
                _appNotificationService.Display($"Failed to delete assistant: {ex.Message}");
            }
        }

        public Task StartChat(AssistantViewModel? assistantViewModel)
        {
            if (assistantViewModel == null)
            {
                return Task.CompletedTask;
            }

            try
            {
                var assistant = assistantViewModel.ToAssistant();
                _navigationService.NavigateTo(NavigationPageKeys.ChatPage, assistant);
            }
            catch (Exception ex)
            {
                _loggerService.Error($"Failed to start new chat, {ex.Message}");
                _appNotificationService.Display($"Failed to start new chat, {ex.Message}");
            }

            return Task.CompletedTask;
        }

        private void SortAssistants(object parameter)
        {
            bool ascending = (bool)parameter;
            var sorted = ascending
                ? Assistants.OrderBy(a => a.Name)
                : Assistants.OrderByDescending(a => a.Name);

            Assistants = new ObservableCollection<AssistantViewModel>(sorted);
        }

        public async Task ShowAssistantHelp()
        {
            await _dialogService.ShowAssistantHelpDialogAsync();
        }
    }
}
