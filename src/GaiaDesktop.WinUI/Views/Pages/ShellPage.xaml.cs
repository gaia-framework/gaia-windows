using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Notifications;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.Shared.ViewModels.Insights;
using GaiaDesktop.Shared.Services.Auth;
using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.WinUI.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using GaiaDesktop.Shared.Services.Session;
using Microsoft.UI.Dispatching;
using System;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Pages
{
    public sealed partial class ShellPage : Page
    {
        private const string SettingsTag = "Settings";

        private DispatcherQueueTimer? _notificationTimer;
        private InfoBar? _inAppNotificationBar;
        private readonly INotificationService _notificationService;
        private readonly IEventAggregator _eventAggregator;
        private bool _isDetached;

        public ShellPageViewModel ViewModel => (ShellPageViewModel)DataContext;

        public ShellPage()
        {
            this.InitializeComponent();

            Loaded += Page_Loaded;
            Unloaded += ShellPage_Unloaded;
            mainNav.DisplayModeChanged += (_, _) => UpdateNavigationInset();

            this.DataContext =
                App.Current.ServiceHost.Services.GetRequiredService<ShellPageViewModel>();

            _notificationService = App.Current.ServiceHost.Services.GetRequiredService<INotificationService>();
            _notificationService.StateChanged += NotificationService_StateChanged;

            var navService = App.Current.ServiceHost.Services.GetRequiredService<INavigationService>();
            navService.MainFrame = ContentFrame;
            ContentFrame.Navigated += ContentFrame_Navigated;

            _eventAggregator = App.Current.ServiceHost.Services.GetRequiredService<IEventAggregator>();
            _eventAggregator.NotificationRaised += EventAggregator_NotificationRaised;

            AttachInAppNotificationBar();
            UpdateNotificationsBadge();

            ContentFrame.Navigate(typeof(ChatPage));
        }

        private void ShellPage_Unloaded(object sender, RoutedEventArgs e)
        {
            if (_isDetached)
            {
                return;
            }

            _isDetached = true;
            DetachActivity();
            if (authorization != null) authorization.AuthorizationChanged -= CodeAccountChanged;
            Loaded -= Page_Loaded;
            Unloaded -= ShellPage_Unloaded;
            _eventAggregator.NotificationRaised -= EventAggregator_NotificationRaised;
            _notificationService.StateChanged -= NotificationService_StateChanged;
            ContentFrame.Navigated -= ContentFrame_Navigated;
            _notificationTimer?.Stop();
            if (_notificationTimer != null)
            {
                _notificationTimer.Tick -= NotificationTimer_Tick;
                _notificationTimer = null;
            }
        }

        private void ContentFrame_Navigated(object sender, NavigationEventArgs e)
        {
            // Sidebar destinations start a fresh visit. Journal and source excursions
            // need their return chain without retaining unrelated top-level pages.
            if (e.NavigationMode == NavigationMode.New && e.Parameter is not
                (IdentityPageVisit or IdentitySourceTarget or InsightsPageVisit or InsightDiscussion or ActivityVisit or DeskMailChat or CodeGithubVisit))
                ContentFrame.BackStack.Clear();

            ViewModel.SetVoicePageActive(e.SourcePageType == typeof(VoiceChatPage));
            SelectCurrentPage(e.SourcePageType);
        }

        private void SelectCurrentPage(Type pageType)
        {
            var tag = pageType.Name switch
            {
                nameof(ChatsPage) => "Chats",
                nameof(AssistantsPage) => "Assistants",
                nameof(ImagesPage) => "Library",
                nameof(PromptsPage) => "Prompts",
                nameof(KnowledgePage) => "Knowledge",
                nameof(SpeechPage) => "Speech",
                nameof(ComputersPage) => "Computers",
                nameof(AgentTeamsPage) => "AgentTeams",
                nameof(CodePage) => "Code",
                nameof(ProjectsPage) => "Projects",
                nameof(IdentityPage) => SettingsTag,
                nameof(InsightsPage) => "Insights",
                nameof(ActivityPage) => "Activity",
                nameof(WatchersPage) => "Watchers",
                nameof(WorkflowsPage) => "Workflows",
                nameof(TasksPage) => "Tasks",
                nameof(ConnectedDevicesPage) => "ConnectedDevices",
                nameof(NotificationsPage) => "Notifications",
                nameof(VoiceChatPage) => "VoiceChat",
                nameof(SettingsPage) or nameof(AccountAccessPage) or nameof(ToolsSettingsPage) or nameof(IntegrationsSettingsPage) => SettingsTag,
                _ => "InstantChat"
            };

            if (tag == SettingsTag)
            {
                mainNav.SelectedItem = mainNav.SettingsItem;
                return;
            }

            foreach (var item in mainNav.MenuItems)
            {
                if (item is NavigationViewItem navigationItem && navigationItem.Tag?.ToString() == tag)
                {
                    mainNav.SelectedItem = navigationItem;
                    break;
                }
            }
        }

        private void NotificationService_StateChanged(object? sender, EventArgs e)
        {
            if (DispatcherQueue != null)
            {
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, UpdateNotificationsBadge);
            }
        }

        private void UpdateNotificationsBadge()
        {
            var unreadCount = _notificationService.UnreadCount;
            NotificationsNavigationItem.InfoBadge = unreadCount > 0
                ? new InfoBadge { Value = unreadCount }
                : null;
        }

        private void EventAggregator_NotificationRaised(object? sender, Shared.Events.NotificationRaisedEvent e)
        {
            if (DispatcherQueue != null)
            {
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, () =>
                {
                    if (_inAppNotificationBar == null)
                    {
                        AttachInAppNotificationBar();
                    }

                    if (_inAppNotificationBar == null)
                    {
                        return;
                    }

                    _inAppNotificationBar.Message = e.Message;
                    _inAppNotificationBar.IsOpen = true;

                    _notificationTimer?.Stop();
                    _notificationTimer = DispatcherQueue.CreateTimer();
                    _notificationTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(e.Duration, 1000));
                    _notificationTimer.IsRepeating = false;
                    _notificationTimer.Tick += NotificationTimer_Tick;
                    _notificationTimer.Start();
                });
            }
        }

        private void NotificationTimer_Tick(DispatcherQueueTimer sender, object args)
        {
            sender.Stop();
            sender.Tick -= NotificationTimer_Tick;

            if (ReferenceEquals(_notificationTimer, sender))
            {
                _notificationTimer = null;
            }

            if (_inAppNotificationBar != null)
            {
                _inAppNotificationBar.IsOpen = false;
            }
        }

        private void AttachInAppNotificationBar()
        {
            if (_inAppNotificationBar != null)
            {
                return;
            }

            if (Content is not Grid rootGrid)
            {
                return;
            }

            _inAppNotificationBar = new InfoBar
            {
                MaxWidth = 420,
                Margin = new Thickness(24, 16, 24, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Top,
                IsClosable = true,
                IsOpen = false,
                IsIconVisible = false,
                Severity = InfoBarSeverity.Informational
            };

            Grid.SetRow(_inAppNotificationBar, 1);
            rootGrid.Children.Add(_inAppNotificationBar);
        }

        private async void mainNav_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
        {
            var tag = args.IsSettingsInvoked ? SettingsTag : args.InvokedItemContainer?.Tag?.ToString();

            if (tag == "PictureInPicture")
            {
                App.Current.ServiceHost.Services.GetRequiredService<IWindowManagerService>().ToggleCompactOverlayMode();
                return;
            }

            if (tag == "VoiceCompanion")
            {
                await App.Current.ServiceHost.Services.GetRequiredService<IVoiceCompanionWindowService>().ShowAsync();
                return;
            }

            if (tag != null)
            {
                var previousPage = ContentFrame.Content;
                ViewModel.NavigationViewItemInvokedCommand.Execute(tag);
                if (previousPage is Page page && ReferenceEquals(ContentFrame.Content, previousPage) &&
                    (args.IsSettingsInvoked || args.InvokedItemContainer is NavigationViewItem { SelectsOnInvoked: true }))
                {
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (ReferenceEquals(ContentFrame.Content, page)) SelectCurrentPage(page.GetType());
                    });
                }
            }

            if (mainNav.DisplayMode != NavigationViewDisplayMode.Expanded
                && (args.IsSettingsInvoked || args.InvokedItemContainer is NavigationViewItem { SelectsOnInvoked: true }))
            {
                mainNav.IsPaneOpen = false;
            }
        }

        public static T? FindParent<T>(DependencyObject child) where T : DependencyObject
        {
            DependencyObject? parentObject = VisualTreeHelper.GetParent(child);

            if (parentObject == null) return null;

            if (parentObject is T parent)
            {
                return parent;
            }
            else
            {
                return FindParent<T>(parentObject);
            }
        }

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            UpdateNavigationInset();
            AttachActivity();
            if (authorization != null) authorization.AuthorizationChanged += CodeAccountChanged;
            _ = DiscoverCodeAsync();

            if (App.MainWindow != null)
            {
                TitleBarHelper.ExpandViewIntoTitleBar(App.MainWindow, CustomTitleBar);
                TitleBarHelper.SetupTitleBar(App.MainWindow);
            }

            _ = InitializeShellServicesAsync();
        }

        private void UpdateNavigationInset()
        {
            ContentFrame.Margin = mainNav.DisplayMode == NavigationViewDisplayMode.Minimal
                ? new Thickness(0, 40, 0, 0)
                : new Thickness(0);
        }

        private static async Task InitializeShellServicesAsync()
        {
            var userSessionService = App.Current.ServiceHost.Services.GetRequiredService<IUserSessionService>();
            var notificationService = App.Current.ServiceHost.Services.GetRequiredService<INotificationService>();
            var conversationService = App.Current.ServiceHost.Services.GetRequiredService<IConversationService>();

            try
            {
                await Task.WhenAll(
                    notificationService.EnsureInitializedAsync(),
                    conversationService.EnsureHydratedCursorAsync());
            }
            catch
            {
                // Start the session even if one of the hydration requests fails.
            }

            await userSessionService.EnsureStartedAsync();
        }
    }
}
