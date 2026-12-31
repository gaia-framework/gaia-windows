using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Conversations;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Models.Notifications;
using Gaia.Sdk.Contracts.Models.Notifications;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.Services.Notifications;
using System.Globalization;

namespace GaiaDesktop.Shared.ViewModels.Pages
{
    public sealed class NotificationsPageViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject, IDisposable
    {
        private readonly INotificationService _notificationService;
        private readonly IConversationService _conversationService;
        private readonly INavigationService _navigationService;
        private readonly IDispatcherService _dispatcherService;
        private readonly IInAppNotificationService _appNotificationService;
        private readonly ILoggerService _loggerService;

        private ObservableCollection<NotificationCardViewModel> _notifications = new();
        private ObservableCollection<NotificationPreferenceRowViewModel> _preferenceRows = new();
        private NotificationCardViewModel? _selectedNotification;
        private bool _isLoading;
        private int _unreadCount;

        public NotificationsPageViewModel(
            INotificationService notificationService,
            IConversationService conversationService,
            INavigationService navigationService,
            IDispatcherService dispatcherService,
            IInAppNotificationService appNotificationService,
            ILoggerService loggerService)
        {
            _notificationService = notificationService;
            _conversationService = conversationService;
            _navigationService = navigationService;
            _dispatcherService = dispatcherService;
            _appNotificationService = appNotificationService;
            _loggerService = loggerService;

            _notificationService.StateChanged += OnNotificationStateChanged;

            LoadedCommand = new AsyncRelayCommand(LoadAsync);
            RefreshCommand = new AsyncRelayCommand(RefreshAsync);
            MarkAllReadCommand = new AsyncRelayCommand(MarkAllReadAsync);
            SavePreferencesCommand = new AsyncRelayCommand(SavePreferencesAsync);
            MarkReadCommand = new AsyncRelayCommand<NotificationCardViewModel>(MarkReadAsync);
            MarkUnreadCommand = new AsyncRelayCommand<NotificationCardViewModel>(MarkUnreadAsync);
            ArchiveCommand = new AsyncRelayCommand<NotificationCardViewModel>(ArchiveAsync);
            DeleteCommand = new AsyncRelayCommand<NotificationCardViewModel>(DeleteAsync);
            OpenNotificationCommand = new AsyncRelayCommand<NotificationCardViewModel>(OpenNotificationAsync);
        }

        public event EventHandler? RequestClose;

        public ICommand LoadedCommand { get; }
        public ICommand RefreshCommand { get; }
        public ICommand MarkAllReadCommand { get; }
        public ICommand SavePreferencesCommand { get; }
        public ICommand MarkReadCommand { get; }
        public ICommand MarkUnreadCommand { get; }
        public ICommand ArchiveCommand { get; }
        public ICommand DeleteCommand { get; }
        public ICommand OpenNotificationCommand { get; }

        public ObservableCollection<NotificationCardViewModel> Notifications
        {
            get => _notifications;
            private set
            {
                SetProperty(ref _notifications, value);
                OnPropertyChanged(nameof(IsNotificationsEmpty));
            }
        }

        public ObservableCollection<NotificationPreferenceRowViewModel> PreferenceRows
        {
            get => _preferenceRows;
            private set => SetProperty(ref _preferenceRows, value);
        }

        public NotificationCardViewModel? SelectedNotification
        {
            get => _selectedNotification;
            set => SetProperty(ref _selectedNotification, value);
        }

        public bool IsLoading
        {
            get => _isLoading;
            private set => SetProperty(ref _isLoading, value);
        }

        public int UnreadCount
        {
            get => _unreadCount;
            private set
            {
                if (SetProperty(ref _unreadCount, value))
                {
                    OnPropertyChanged(nameof(UnreadCountLabel));
                    OnPropertyChanged(nameof(CanMarkAllRead));
                }
            }
        }

        public bool IsNotificationsEmpty => Notifications.Count == 0;

        public bool CanMarkAllRead => UnreadCount > 0;

        public string UnreadCountLabel => $"Unread: {UnreadCount}";

        public void Dispose()
        {
            _notificationService.StateChanged -= OnNotificationStateChanged;
        }

        private async void OnNotificationStateChanged(object? sender, EventArgs e)
        {
            await _dispatcherService.RunOnUIThreadAsync(SyncFromService);
        }

        public async Task LoadAsync()
        {
            try
            {
                IsLoading = true;
                await _notificationService.EnsureInitializedAsync();
                SyncFromService();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to load notifications");
                _appNotificationService.Display(ex.Message);
            }
            finally
            {
                IsLoading = false;
            }
        }

        private async Task RefreshAsync()
        {
            try
            {
                IsLoading = true;
                await _notificationService.RefreshAsync();
                SyncFromService();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to refresh notifications");
                _appNotificationService.Display(ex.Message);
            }
            finally
            {
                IsLoading = false;
            }
        }

        private void SyncFromService()
        {
            var selectedId = SelectedNotification?.Id;
            var notifications = _notificationService.Notifications
                .Where(notification => !notification.Archived)
                .Select(notification => new NotificationCardViewModel(notification))
                .ToList();

            Notifications = new ObservableCollection<NotificationCardViewModel>(notifications);
            SelectedNotification = Notifications.FirstOrDefault(notification => notification.Id == selectedId);
            UnreadCount = _notificationService.UnreadCount;

            SyncPreferenceRows(_notificationService.Preferences);
        }

        private static IEnumerable<NotificationPreferenceRowViewModel> CreateDefaultPreferenceRows()
        {
            return NotificationPreferenceCategories.SupportedBy(null).Select(category =>
                new NotificationPreferenceRowViewModel(category, GetCategoryLabel(category), GetCategoryDescription(category), false, false));
        }

        private void SyncPreferenceRows(NotificationPreferences? preferences)
        {
            var nextPreferences = NotificationPreferenceCategories.SupportedBy(preferences)
                .Where(category => category != NotificationPreferenceCategories.Insights).Select(category =>
            {
                var preference = preferences?.Categories.TryGetValue(category, out var existingPreference) == true
                    ? existingPreference
                    : new NotificationChannelPreference();

                return new
                {
                    Category = category,
                    preference.Toast,
                    preference.Push,
                };
            }).ToList();

            if (PreferenceRows.Count == nextPreferences.Count
                && PreferenceRows.Select(row => row.Category).SequenceEqual(nextPreferences.Select(row => row.Category), StringComparer.Ordinal))
            {
                for (var index = 0; index < PreferenceRows.Count; index++)
                {
                    PreferenceRows[index].Update(nextPreferences[index].Toast, nextPreferences[index].Push);
                }

                return;
            }

            PreferenceRows = new ObservableCollection<NotificationPreferenceRowViewModel>(
                nextPreferences.Select(row => new NotificationPreferenceRowViewModel(
                    row.Category,
                    GetCategoryLabel(row.Category),
                    GetCategoryDescription(row.Category),
                    row.Toast,
                    row.Push)));
        }

        private async Task SavePreferencesAsync()
        {
            try
            {
                var request = new UpdateNotificationPreferencesRequest
                {
                    Categories = PreferenceRows.ToDictionary(
                        row => row.Category,
                        row => new NotificationChannelPreference
                        {
                            Toast = row.ToastEnabled,
                            Push = row.PushEnabled,
                        })
                };

                await _notificationService.UpdatePreferencesAsync(request);
                _appNotificationService.Display("Notification preferences saved.");
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to save notification preferences");
                _appNotificationService.Display(ex.Message);
            }
        }

        private async Task MarkReadAsync(NotificationCardViewModel? notification)
        {
            if (notification == null)
            {
                return;
            }

            await _notificationService.MarkAsReadAsync(notification.Id);
        }

        private async Task MarkAllReadAsync()
        {
            if (!CanMarkAllRead)
            {
                return;
            }

            try
            {
                await _notificationService.MarkAllAsReadAsync();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to mark all notifications as read");
                _appNotificationService.Display(ex.Message);
            }
        }

        private async Task MarkUnreadAsync(NotificationCardViewModel? notification)
        {
            if (notification == null)
            {
                return;
            }

            await _notificationService.MarkAsUnreadAsync(notification.Id);
        }

        private async Task ArchiveAsync(NotificationCardViewModel? notification)
        {
            if (notification == null)
            {
                return;
            }

            await _notificationService.ArchiveAsync(notification.Id);
        }

        private async Task DeleteAsync(NotificationCardViewModel? notification)
        {
            if (notification == null)
            {
                return;
            }

            await _notificationService.DeleteAsync(notification.Id);
        }

        private async Task OpenNotificationAsync(NotificationCardViewModel? notification)
        {
            if (notification == null)
            {
                return;
            }

            if (notification.IsInsight && !IsCurrentInsight(notification))
                return;

            if (notification.IsActivity && !IsCurrentActivity(notification))
                return;

            if (!notification.Read)
            {
                try
                {
                    await _notificationService.MarkAsReadAsync(notification.Id);
                }
                catch (Exception ex)
                {
                    _loggerService.Error(ex, "Failed to mark notification as read before opening");
                }
            }

            await NavigateAsync(notification);
        }

        private async Task NavigateAsync(NotificationCardViewModel notification)
        {
            if (notification.IsActivity)
            {
                if (!IsCurrentActivity(notification))
                    return;

                _navigationService.NavigateTo(NavigationPageKeys.ActivityPage, notification.AssignmentId);
                RequestClose?.Invoke(this, EventArgs.Empty);
                return;
            }

            if (notification.IsInsight)
            {
                if (!IsCurrentInsight(notification))
                    return;

                _navigationService.NavigateTo(NavigationPageKeys.InsightsPage, notification.InsightId);
                RequestClose?.Invoke(this, EventArgs.Empty);
                return;
            }

            if (notification.OpensLibrary)
            {
                _navigationService.NavigateTo(NavigationPageKeys.LibraryPage, notification.MediaId);
                RequestClose?.Invoke(this, EventArgs.Empty);
                return;
            }
            if (notification.WorkflowRunId is { } runId)
            {
                _navigationService.NavigateTo(NavigationPageKeys.WorkflowsPage, runId);
                RequestClose?.Invoke(this, EventArgs.Empty);
                return;
            }
            if (notification.WatcherId is { } watcherId)
            {
                _navigationService.NavigateTo(NavigationPageKeys.WatchersPage, watcherId);
                RequestClose?.Invoke(this, EventArgs.Empty);
                return;
            }

            var conversationId = notification.TargetConversationId;
            if (!string.IsNullOrWhiteSpace(conversationId))
            {
                var conversation = await _conversationService.GetConversationByIdAsync(conversationId);
                var dto = conversation != null
                    ? ConversationDto.FromConversation(conversation)
                    : new ConversationDto
                    {
                        Id = conversationId,
                        Title = notification.Title,
                        CreatedAt = notification.CreatedAt.UtcDateTime,
                        Model = string.Empty,
                    };

                _navigationService.NavigateTo(NavigationPageKeys.ChatPage, dto);
                RequestClose?.Invoke(this, EventArgs.Empty);
                return;
            }

            if (string.Equals(notification.ActionType, "open_settings", StringComparison.Ordinal)
                || (!string.IsNullOrWhiteSpace(notification.Href) && notification.Href.Contains("settings", StringComparison.OrdinalIgnoreCase)))
            {
                _navigationService.NavigateTo(NavigationPageKeys.SettingsPage);
            }
        }

        private bool IsCurrentActivity(NotificationCardViewModel notification) =>
            new AppNotificationTarget("activity", notification.AssignmentId) { NotificationId = notification.Id }
                .MatchesActivity(_notificationService.Preferences?.UserId, _notificationService.Notifications);

        private bool IsCurrentInsight(NotificationCardViewModel notification)
        {
            var target = notification.InsightId == null ? AppNotificationTarget.InsightsInbox
                : new AppNotificationTarget("insight", notification.InsightId);
            return InsightPush.MatchesActivation(target with { NotificationId = notification.Id },
                _notificationService.Preferences?.UserId, _notificationService.Notifications);
        }

        private static string GetCategoryLabel(string category)
        {
            return category switch
            {
                NotificationPreferenceCategories.ScheduledTasks => "Scheduled tasks",
                NotificationPreferenceCategories.Security => "Security",
                NotificationPreferenceCategories.AccountRecovery => "Account recovery",
                NotificationPreferenceCategories.Integrations => "Integrations",
                NotificationPreferenceCategories.ConversationResponses => "Conversation responses",
                NotificationPreferenceCategories.DeviceRules => "Device rules",
                NotificationPreferenceCategories.Watchers => "Watchers",
                NotificationPreferenceCategories.Workflows => "Workflows",
                _ => category,
            };
        }

        private static string GetCategoryDescription(string category)
        {
            return category switch
            {
                NotificationPreferenceCategories.Watchers => "Alerts when your watcher conditions match.",
                NotificationPreferenceCategories.Workflows => "Notifications sent by workflow steps.",
                NotificationPreferenceCategories.ScheduledTasks => "Background runs, scheduled jobs, and video or music generation finishing or failing.",
                NotificationPreferenceCategories.Security => "Password changes, passkeys, TOTP, and other security-sensitive account activity.",
                NotificationPreferenceCategories.AccountRecovery => "Account recovery requests, approvals, and access restoration outcomes.",
                NotificationPreferenceCategories.Integrations => "Integration connect, disconnect, expiry, and reconnect-required events.",
                NotificationPreferenceCategories.ConversationResponses => "Future long-running response completions that should surface outside the thread itself.",
                NotificationPreferenceCategories.DeviceRules => "Connected-device event rules, such as motion or sensor alerts.",
                _ => string.Empty,
            };
        }
    }

    public sealed class NotificationCardViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        private readonly NotificationItem _notification;

        public NotificationCardViewModel(NotificationItem notification)
        {
            _notification = notification;
        }

        public string Id => _notification.Id;
        public string Title => _notification.Title;
        public string Preview => _notification.Preview;
        public string? Body => HasDistinctBody(_notification.Preview, _notification.Body) ? _notification.Body : null;
        public bool Read => _notification.Read;
        public string Priority => _notification.Priority;
        public DateTimeOffset CreatedAt => _notification.CreatedAt;
        public string CreatedAtLabel => _notification.CreatedAt.LocalDateTime.ToString("g", CultureInfo.CurrentCulture);
        public string? ActionType => _notification.Action?.Type;
        public string? Href => _notification.Action?.Href;
        private AppNotificationTarget? Library => ActionType == "open_url" ? AppNotificationTarget.FromLibraryHref(Href) : null;

        public bool OpensLibrary => Library != null;

        public string? MediaId => Library?.TargetId;

        public string? WatcherId => ActionType == "open_watcher" ? _notification.Action?.TargetId ?? _notification.SourceId : null;
        public string? WorkflowRunId => ActionType == "open_workflow_run" ? _notification.Action?.TargetId ?? _notification.SourceId : null;
        public bool IsInsight => ActionType == "open_insight" || _notification.Type.StartsWith("insight.", StringComparison.Ordinal);
        public string? InsightId => ActionType == "open_insight" && AppNotificationTarget.IsInsightId(_notification.Action?.TargetId)
            ? _notification.Action?.TargetId : null;
        public bool IsActivity => ActionType == "open_activity" || _notification.Type == "activity.updated";
        public string? AssignmentId => ActionType == "open_activity" && Guid.TryParseExact(_notification.Action?.TargetId, "D", out _)
            ? _notification.Action?.TargetId : null;
        public string? TargetConversationId => !IsInsight && !IsActivity && !OpensLibrary && WatcherId is null && WorkflowRunId is null
            ? _notification.Action?.TargetId ?? _notification.SourceId : null;
        public bool CanOpen => AssignmentId != null || IsInsight || OpensLibrary || !string.IsNullOrWhiteSpace(WatcherId) || !string.IsNullOrWhiteSpace(WorkflowRunId)
            || !string.IsNullOrWhiteSpace(TargetConversationId)
            || string.Equals(ActionType, "open_settings", StringComparison.Ordinal)
            || (!string.IsNullOrWhiteSpace(Href) && Href.Contains("settings", StringComparison.OrdinalIgnoreCase));

        private static bool HasDistinctBody(string preview, string? body)
        {
            if (string.IsNullOrWhiteSpace(body))
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(preview))
            {
                return true;
            }

            return !string.Equals(
                preview.Trim(),
                body.Trim(),
                StringComparison.Ordinal);
        }
    }

    public sealed class NotificationPreferenceRowViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        private bool _toastEnabled;
        private bool _pushEnabled;

        public NotificationPreferenceRowViewModel(string category, string label, string description, bool toastEnabled, bool pushEnabled)
        {
            Category = category;
            Label = label;
            Description = description;
            _toastEnabled = toastEnabled;
            _pushEnabled = pushEnabled;
        }

        public string Category { get; }
        public string Label { get; }
        public string Description { get; }

        public bool ToastEnabled
        {
            get => _toastEnabled;
            set => SetProperty(ref _toastEnabled, value);
        }

        public bool PushEnabled
        {
            get => _pushEnabled;
            set => SetProperty(ref _pushEnabled, value);
        }

        public void Update(bool toastEnabled, bool pushEnabled)
        {
            ToastEnabled = toastEnabled;
            PushEnabled = pushEnabled;
        }
    }
}
