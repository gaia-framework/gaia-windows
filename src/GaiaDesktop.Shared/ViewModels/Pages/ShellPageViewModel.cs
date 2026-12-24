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

        private static NavigationPageKeys ConvertTagToPageKey(string tag)
        {
            if (tag == "ChatPage") return NavigationPageKeys.ChatPage;
            if (tag == "Assistants") return NavigationPageKeys.AssistantsPage;
            if (tag == "Chats") return NavigationPageKeys.ChatsPage;
            if (tag == "Settings") return NavigationPageKeys.SettingsPage;
            if (tag == "New Image") return NavigationPageKeys.ChatPage;
            if (tag == "Prompts") return NavigationPageKeys.PromptsPage;
            if (tag == "Knowledge") return NavigationPageKeys.KnowledgePage;
            if (tag == "Speech") return NavigationPageKeys.SpeechPage;
            if (tag == "Computers") return NavigationPageKeys.ComputersPage;
            if (tag == "AgentTeams") return NavigationPageKeys.AgentTeamsPage;
            if (tag == "Code") return NavigationPageKeys.CodePage;
            if (tag == "Projects") return NavigationPageKeys.ProjectsPage;
            if (tag == "Insights") return NavigationPageKeys.InsightsPage;
            if (tag == "Activity") return NavigationPageKeys.ActivityPage;
            if (tag == "Watchers") return NavigationPageKeys.WatchersPage;
            if (tag == "Workflows") return NavigationPageKeys.WorkflowsPage;
            if (tag == "Tasks") return NavigationPageKeys.TasksPage;
            if (tag == "Library") return NavigationPageKeys.LibraryPage;
            if (tag == "ConnectedDevices") return NavigationPageKeys.ConnectedDevicesPage;
            if (tag == "Notifications") return NavigationPageKeys.NotificationsPage;
            if (tag == "VoiceChat") return NavigationPageKeys.VoiceChatPage;
            return NavigationPageKeys.ChatPage;
        }
    }
}
