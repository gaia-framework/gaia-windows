using CommunityToolkit.Mvvm.Input;
using GaiaDesktop.Shared.Dto;
using Gaia.Sdk.Contracts.Dto;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Models.Prompts;
using Gaia.Sdk.Contracts.Models.Prompts.Api;
using GaiaDesktop.Shared.Models.Prompts.Api;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Prompts;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;

namespace GaiaDesktop.Shared.ViewModels.Pages
{
    public sealed class PromptsPageViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        private readonly IInAppNotificationService _appNotificationService;
        private readonly INavigationService _navigationService;
        private readonly ILoggerService _loggerService;
        private readonly IPromptsService _promptsService;

        private ObservableCollection<PromptCardViewModel> _prompts = new();
        private PromptCardViewModel? _selectedPrompt;
        private bool _isLoading;

        public PromptsPageViewModel(
            IInAppNotificationService appNotificationService,
            INavigationService navigationService,
            ILoggerService loggerService,
            IPromptsService promptsService)
        {
            _appNotificationService = appNotificationService;
            _navigationService = navigationService;
            _loggerService = loggerService;
            _promptsService = promptsService;

            LoadedCommand = new AsyncRelayCommand(LoadPromptsAsync);
            SelectPromptCommand = new AsyncRelayCommand<PromptCardViewModel>(SelectPromptAsync);
        }

        public ICommand LoadedCommand { get; }
        public ICommand SelectPromptCommand { get; }

        public bool IsLoading
        {
            get => _isLoading;
            private set => SetProperty(ref _isLoading, value);
        }

        public bool IsPromptsEmpty => Prompts.Count == 0;

        public ObservableCollection<PromptCardViewModel> Prompts
        {
            get => _prompts;
            private set
            {
                SetProperty(ref _prompts, value);
                OnPropertyChanged(nameof(IsPromptsEmpty));
            }
        }

        public PromptCardViewModel? SelectedPrompt
        {
            get => _selectedPrompt;
            set => SetProperty(ref _selectedPrompt, value);
        }

        private Task SelectPromptAsync(PromptCardViewModel? prompt)
        {
            SelectedPrompt = prompt;
            return Task.CompletedTask;
        }

        public async Task LoadPromptsAsync()
        {
            try
            {
                IsLoading = true;

                var prompts = await _promptsService.ListPromptsAsync();
                var ordered = prompts
                    .OrderByDescending(p => p.CreatedAt)
                    .Select(p => new PromptCardViewModel(p));

                Prompts = new ObservableCollection<PromptCardViewModel>(ordered);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to load prompts");
                _appNotificationService.Display(ex.Message);
                Prompts = new ObservableCollection<PromptCardViewModel>();
            }
            finally
            {
                IsLoading = false;
            }
        }

        public void NotifySelectPrompt(string actionLabel)
        {
            _appNotificationService.Display($"Please select a prompt to {actionLabel}.");
        }

        public async Task CreatePromptAsync(PromptUpsertDraft draft)
        {
            try
            {
                var req = new CreatePromptRequest
                {
                    Name = draft.Name,
                    Description = draft.Description,
                    Content = draft.Content.ToList()
                };

                var created = await _promptsService.CreatePromptAsync(req);

                // Insert at top
                Prompts.Insert(0, new PromptCardViewModel(created));
                OnPropertyChanged(nameof(IsPromptsEmpty));

                _appNotificationService.Display("Prompt created successfully.");
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to create prompt");
                _appNotificationService.Display(ex.Message);
            }
        }

        public async Task UpdatePromptAsync(PromptCardViewModel target, PromptUpsertDraft draft)
        {
            try
            {
                var req = new UpdatePromptRequest
                {
                    Name = draft.Name,
                    Description = draft.Description,
                    Content = draft.Content.ToList()
                };

                var updated = await _promptsService.UpdatePromptAsync(target.Id, req);

                target.Update(updated);
                _appNotificationService.Display("Prompt updated successfully.");
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to update prompt");
                _appNotificationService.Display(ex.Message);
            }
        }

        public async Task DeletePromptAsync(PromptCardViewModel target)
        {
            try
            {
                await _promptsService.DeletePromptAsync(target.Id);

                Prompts.Remove(target);
                if (ReferenceEquals(SelectedPrompt, target))
                    SelectedPrompt = null;

                OnPropertyChanged(nameof(IsPromptsEmpty));
                _appNotificationService.Display("Prompt deleted successfully.");
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to delete prompt");
                _appNotificationService.Display(ex.Message);
            }
        }

        public Task StartChatFromPromptAsync(PromptCardViewModel prompt, System.Collections.Generic.IReadOnlyDictionary<string, string> values)
        {
            try
            {
                var rendering = PromptTemplate.Render(prompt.ContentPieces, values);
                if (!rendering.IsComplete)
                {
                    _appNotificationService.Display("Fill every prompt variable before starting the chat.");
                    return Task.CompletedTask;
                }

                var promptDto = new PromptDto
                {
                    Title = prompt.Name,
                    Content = rendering.Text,
                    PromptType = PromptType.Standard,
                    IsActive = false
                };

                _navigationService.NavigateTo(NavigationPageKeys.ChatPage, promptDto);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to start chat from prompt");
                _appNotificationService.Display(ex.Message);
            }

            return Task.CompletedTask;
        }
    }
}
