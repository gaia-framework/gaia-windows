using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Services.Auth;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Voice;
using System.ComponentModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;

namespace GaiaDesktop.Shared.ViewModels.Pages
{
    public class ShellPageViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        private readonly IAuthService _authService;
        private readonly IDialogService _dialogService;
        private readonly IEventAggregator _eventAggregator;
        private readonly INavigationService _navigationService;
        private readonly IVoiceSessionManager _voiceSession;
        private bool _isVoicePageActive;

        public ShellPageViewModel(
            IAuthService authService,
            IDialogService dialogService,
            IEventAggregator eventAggregator,
            INavigationService navigationService,
            IVoiceSessionManager voiceSession)
        {
            _authService = authService;
            _dialogService = dialogService;
            _eventAggregator = eventAggregator;
            _navigationService = navigationService;
            _voiceSession = voiceSession;
            _voiceSession.PropertyChanged += VoiceSession_PropertyChanged;

            NavigationViewItemInvokedCommand =
               new AsyncRelayCommand<string>(OnNavigationViewItemInvoked);
            OpenVoiceChatCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(OpenVoiceChat);

        }

        public ICommand NavigationViewItemInvokedCommand { get; set; }
        public ICommand OpenVoiceChatCommand { get; }
        public IVoiceSessionManager VoiceSession => _voiceSession;
        public bool ShowVoiceChromeEntry => VoiceSession.ShowShellVoiceDock && !IsVoicePageActive;

        public bool IsVoicePageActive
        {
            get => _isVoicePageActive;
            private set
            {
                if (SetProperty(ref _isVoicePageActive, value))
                {
                    OnPropertyChanged(nameof(ShowVoiceChromeEntry));
                }
            }
        }

        public void SetVoicePageActive(bool isActive)
        {
            IsVoicePageActive = isActive;
        }

        private void VoiceSession_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            OnPropertyChanged(nameof(VoiceSession));
            OnPropertyChanged(nameof(ShowVoiceChromeEntry));
        }

        private void OpenVoiceChat()
        {
            _navigationService.NavigateTo(NavigationPageKeys.VoiceChatPage);
        }

        private async Task OnNavigationViewItemInvoked(string? parameter)
        {
            if (parameter is string tag)
            {
                switch (tag)
                {
                    case "CreateAssistant":
                        await _dialogService.ShowCreateAssistantDialogAsync();
                        break;
                    case "NewChat":
                        await _dialogService.ShowNewChatDialogAsync();
                        break;
                    case "Logout":
                        await _authService.LogoutAsync();
                        _eventAggregator.PublishLogoutRequested(new LogoutRequestedEvent());
                        break;
                    default:
                        _navigationService.NavigateTo(ConvertTagToPageKey(tag));
                        break;
                }
            }
        }

        private static NavigationPageKeys ConvertTagToPageKey(string tag) => tag switch
        {
            "Assistants" => NavigationPageKeys.AssistantsPage,
            "Chats" => NavigationPageKeys.ChatsPage,
            "Settings" => NavigationPageKeys.SettingsPage,
            "Prompts" => NavigationPageKeys.PromptsPage,
            "Knowledge" => NavigationPageKeys.KnowledgePage,
            "Speech" => NavigationPageKeys.SpeechPage,
            "Computers" => NavigationPageKeys.ComputersPage,
            "AgentTeams" => NavigationPageKeys.AgentTeamsPage,
            "Code" => NavigationPageKeys.CodePage,
            "Projects" => NavigationPageKeys.ProjectsPage,
            "Insights" => NavigationPageKeys.InsightsPage,
            "Activity" => NavigationPageKeys.ActivityPage,
            "Watchers" => NavigationPageKeys.WatchersPage,
            "Workflows" => NavigationPageKeys.WorkflowsPage,
            "Tasks" => NavigationPageKeys.TasksPage,
            "Library" => NavigationPageKeys.LibraryPage,
            "ConnectedDevices" => NavigationPageKeys.ConnectedDevicesPage,
            "Notifications" => NavigationPageKeys.NotificationsPage,
            "VoiceChat" => NavigationPageKeys.VoiceChatPage,
            _ => NavigationPageKeys.ChatPage
        };
    }
}
