using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Conversations;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Events;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Conversations;
using Gaia.Sdk.Core;
using GaiaDesktop.Shared.Models.Dialogs;
using GaiaDesktop.Shared.Services.Assistants;
using Gaia.Sdk.Projects;
using System.Threading;
using GaiaDesktop.Shared.Services.Session;
using GaiaDesktop.Shared.Models.Session;
using System.Net;

namespace GaiaDesktop.Shared.ViewModels.Pages
{
    public sealed class ChatsPageViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject, IDisposable
    {
        private readonly IDialogService _dialogService;
        private readonly IInAppNotificationService _appNotificationService;
        private readonly IEventAggregator _eventAggregator;
        private readonly ILoggerService _loggerService;
        private readonly IConversationService _conversationService;
        private readonly IAssistantService _assistantService;
        private readonly ProjectsClient _projectsClient;
        private readonly IGaiaAuthorizationNotifications? _chatAuthorization;
        private readonly IGaiaEndpointProvider? _chatEndpoint;
        private readonly CancellationTokenSource _lifetime = new();
        private Dictionary<string, string> _projectNames = new();
        private bool _loadingProjectNames;
        private readonly IUserSessionService? _session;
        private readonly IDispatcherService? _dispatcher;
        private readonly HashSet<string> _removed = [];
        private int _loadVersion;
        private int _changeVersion;
        private bool _loaded;

        private ObservableCollection<ConversationViewModel> _chats;
        private bool _isChatsPaneOpen;
        private bool _isLoadingChats;

        private ConversationViewModel? _selectedChat;
        private bool _isDisposed;

        public ChatsPageViewModel(
            IDialogService dialogService,
            IInAppNotificationService appNotificationService,
            IEventAggregator eventAggregator,
            ILoggerService loggerService,
            IConversationService conversationService,
            IAssistantService assistantService,
            ProjectsClient projectsClient,
            IGaiaTokenProvider? tokens = null,
            IGaiaEndpointProvider? endpoint = null,
            IUserSessionService? session = null,
            IDispatcherService? dispatcher = null)
        {
            _session = session;
            _dispatcher = dispatcher;
            if (_session != null)
                _session.ConnectionStateChanged += SessionChanged;
            _chatAuthorization = tokens as IGaiaAuthorizationNotifications;
            _chatEndpoint = endpoint;
            _dialogService = dialogService;
            _eventAggregator = eventAggregator;
            _loggerService = loggerService;
            _conversationService = conversationService;
            _assistantService = assistantService;
            _projectsClient = projectsClient;
            _appNotificationService = appNotificationService;

            _eventAggregator.ChatUpdated += OnChatUpdated;
            _eventAggregator.ConversationDeleted += OnConversationDeleted;

            _chats = new ObservableCollection<ConversationViewModel>();

            _isChatsPaneOpen = true;
            _hasOpenTabs = false;

            CreateChatCommand = new AsyncRelayCommand(CreateChat);
            LoadedCommand = new AsyncRelayCommand(LoadChats);
            EditChatCommand = new AsyncRelayCommand<ConversationViewModel>(EditChat);
            DeleteChatCommand = new AsyncRelayCommand<ConversationViewModel>(DeleteChat);
            DeleteSelectedChatCommand = new AsyncRelayCommand(DeleteSelectedChat);
            ShowChatHelpCommand = new AsyncRelayCommand(ShowChatHelp);
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            if (_session != null)
                _session.ConnectionStateChanged -= SessionChanged;
            _lifetime.Cancel();
            _lifetime.Dispose();
            _eventAggregator.ChatUpdated -= OnChatUpdated;
            _eventAggregator.ConversationDeleted -= OnConversationDeleted;
            GC.SuppressFinalize(this);
        }

        public ICommand CreateChatCommand { get; private set; }
        public ICommand LoadedCommand { get; private set; }
        public ICommand EditChatCommand { get; private set; }
        public ICommand DeleteChatCommand { get; private set; }
        public ICommand DeleteSelectedChatCommand { get; private set; }
        public ICommand ShowChatHelpCommand { get; private set; }

        public ObservableCollection<ConversationViewModel> Chats
        {
            get => _chats;
            set => SetProperty(ref _chats, value);
        }

        public IReadOnlyList<ConversationViewModel> PinnedChats { get; private set; } = [];
        public IReadOnlyList<ConversationViewModel> RecentChats { get; private set; } = [];

        public bool HasPins => PinnedChats.Count > 0;
        public bool ShowRecentHeading => HasPins && RecentChats.Count > 0;

        private void UpdateGroups()
        {
            // Match the other clients before splitting into Pinned and Recent. Moving a chat
            // between lists or receiving a new message must not change its number.
            foreach (var title in Chats.GroupBy(chat => chat.Title.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                if (title.Count() == 1)
                {
                    title.First().SetTitleNumber(null);
                    continue;
                }

                var number = 0;
                foreach (var chat in title.OrderBy(chat => chat.CreatedAt).ThenBy(chat => chat.Id, StringComparer.Ordinal))
                    chat.SetTitleNumber(++number);
            }

            var pinned = Chats.Where(chat => chat.IsPinned).OrderByDescending(chat => chat.PinnedAt)
                .ThenBy(chat => chat.Id, StringComparer.Ordinal).ToArray();
            var recent = Chats.Where(chat => !chat.IsPinned).ToArray();
            if (!pinned.SequenceEqual(PinnedChats))
            {
                PinnedChats = pinned;
                OnPropertyChanged(nameof(PinnedChats));
                OnPropertyChanged(nameof(HasPins));
            }

            if (!recent.SequenceEqual(RecentChats))
            {
                RecentChats = recent;
                OnPropertyChanged(nameof(RecentChats));
            }

            OnPropertyChanged(nameof(ShowRecentHeading));
        }

        private void SessionChanged(object? sender, UserSessionConnectionStateChangedEvent args)
        {
            if (args.State == UserSessionConnectionState.Open && _dispatcher != null)
                _ = _dispatcher.RunOnUIThreadAsync(() =>
                {
                    if ((_loaded || ChatListLoadFailed) && !_isDisposed)
                        _ = LoadChats();
                });
        }

        public async Task TogglePinAsync(ConversationViewModel chat)
        {
            if (_isDisposed || !chat.CanChangePin || string.IsNullOrEmpty(chat.Id) ||
                chat.PinRevision is not long revision || !Chats.Contains(chat))
                return;

            var generation = _chatAuthorization?.AuthorizationGeneration;
            var endpoint = _chatEndpoint?.ApiBaseUrl;
            bool Current() => !_isDisposed && generation == _chatAuthorization?.AuthorizationGeneration &&
                endpoint == _chatEndpoint?.ApiBaseUrl && chat.CanPin && Chats.Contains(chat);

            var id = chat.Id;
            var desired = !chat.IsPinned;
            chat.PinPending = true;
            try
            {
                var result = await _conversationService.SetPinAsync(id, desired, revision, Guid.NewGuid().ToString("N"), _lifetime.Token);
                if (!Current())
                    return;

                if (result.Id != id || result.PinRevision == null)
                    throw new InvalidOperationException("Missing pin confirmation.");

                _eventAggregator.PublishChatUpdated(new() { Conversation = ConversationDto.FromConversation(result) });
            }
            catch (Exception error)
            {
                await ReconcilePinAsync(chat, id, desired, error, Current);
            }
            finally
            {
                chat.PinPending = false;
            }
        }

        private async Task ReconcilePinAsync(ConversationViewModel chat, string id, bool desired, Exception error, Func<bool> isCurrent)
        {
            if (!isCurrent())
                return;

            if (error is GaiaApiException { StatusCode: HttpStatusCode.Forbidden })
            {
                _eventAggregator.PublishConversationDeleted(new(id));
                _appNotificationService.Display("This chat is no longer available.");
                return;
            }

            // Never retry a write automatically. The original request may have succeeded.
            var fresh = await _conversationService.GetConversationByIdAsync(id);
            if (!isCurrent())
                return;

            if (fresh?.Id == id)
                _eventAggregator.PublishChatUpdated(new() { Conversation = ConversationDto.FromConversation(fresh) });

            if (chat.IsPinned != desired)
                _appNotificationService.Display(error is GaiaApiException { StatusCode: HttpStatusCode.Conflict }
                    ? "Pin changed on another device. Check its current state and try again."
                    : "Couldn’t confirm the pin change. Check your connection and try again.");
        }

        public bool IsChatsPaneOpen
        {
            get => _isChatsPaneOpen;
            set => SetProperty(ref _isChatsPaneOpen, value);
        }

        public bool IsLoadingChats
        {
            get => _isLoadingChats;
            set
            {
                if (SetProperty(ref _isLoadingChats, value))
                {
                    OnPropertyChanged(nameof(HasChats));
                    OnPropertyChanged(nameof(ShouldShowEmptyState));
                }
            }
        }

        public ConversationViewModel? SelectedChat
        {
            get => _selectedChat;
            set
            {
                SetProperty(ref _selectedChat, value);
                OnPropertyChanged(nameof(IsChatSelected));
            }
        }

        public bool IsChatsEmpty => Chats.Count < 1;
        public bool HasChats => !IsLoadingChats && !IsChatsEmpty;
        public bool ShouldShowEmptyState => !IsLoadingChats && !ChatListLoadFailed && IsChatsEmpty;

        public bool ChatListLoadFailed
        {
            get;
            private set
            {
                if (SetProperty(ref field, value))
                    OnPropertyChanged(nameof(ShouldShowEmptyState));
            }
        }
        public bool IsChatSelected => SelectedChat != null;

        private bool _hasOpenTabs;
        public bool HasOpenTabs
        {
            get => _hasOpenTabs;
            set => SetProperty(ref _hasOpenTabs, value);
        }

        private async Task CreateChat()
        {
            await _dialogService.ShowNewChatDialogAsync();
        }

        private void OnChatUpdated(object? sender, ChatUpdatedEvent e)
        {
            if (_isDisposed || _removed.Contains(e.Conversation.Id))
                return;

            _changeVersion++;
            var existingConversation = Chats.FirstOrDefault(chat => chat.Id == e.Conversation.Id);
            var previousProject = existingConversation?.ProjectId;
            ConversationViewModel row;
            if (existingConversation != null)
            {
                if (existingConversation.SummaryVersion.HasValue
                    && e.Conversation.SummaryVersion.HasValue
                    && existingConversation.SummaryVersion.Value > e.Conversation.SummaryVersion.Value)
                {
                    return;
                }

                var previousActivity = existingConversation.LastActivityAt ?? existingConversation.CreatedAt;
                existingConversation.UpdateFromDto(e.Conversation);
                row = existingConversation;

                ReorderIfActivityChanged(row, previousActivity);

                if (SelectedChat?.Id == existingConversation.Id && !ReferenceEquals(SelectedChat, existingConversation))
                {
                    SelectedChat = existingConversation;
                }
            }
            else
            {
                row = InsertConversation(e.Conversation);
            }

            row.ResolveProjectName(_projectNames);
            if (row.ProjectId is { } projectId && projectId != previousProject && !_projectNames.ContainsKey(projectId))
                _ = LoadProjectNamesAsync();

            UpdateGroups();
            OnPropertyChanged(nameof(IsChatsEmpty));
            OnPropertyChanged(nameof(HasChats));
            OnPropertyChanged(nameof(ShouldShowEmptyState));
        }

        private ConversationViewModel InsertConversation(ConversationDto conversation)
        {
            var targetConversation = ConversationViewModel.FromDto(conversation);
            if (string.IsNullOrWhiteSpace(targetConversation.Title))
                targetConversation.Title = "Chat";
            if (targetConversation.CreatedAt == default)
                targetConversation.CreatedAt = DateTime.UtcNow;

            var insertIndex = DetermineInsertIndex(targetConversation, null);
            Chats.Insert(insertIndex, targetConversation);

            if (SelectedChat?.Id == targetConversation.Id)
            {
                SelectedChat = targetConversation;
            }

            return targetConversation;
        }

        private void ReorderIfActivityChanged(ConversationViewModel row, DateTime previousActivity)
        {
            // A metadata update must not reorder conversations with identical timestamps.
            if ((row.LastActivityAt ?? row.CreatedAt) != previousActivity)
            {
                var currentIndex = Chats.IndexOf(row);
                var targetIndex = DetermineInsertIndex(row, currentIndex);

                if (targetIndex != currentIndex)
                    Chats.Move(currentIndex, targetIndex);
            }
        }

        private void OnConversationDeleted(object? sender, ConversationDeletedEvent e)
        {
            _removed.Add(e.ConversationId);
            _changeVersion++;
            var conversation = Chats.FirstOrDefault(chat => chat.Id == e.ConversationId);
            if (conversation == null)
            {
                return;
            }

            if (SelectedChat?.Id == e.ConversationId)
            {
                SelectedChat = null;
            }

            Chats.Remove(conversation);
            UpdateGroups();
            OnPropertyChanged(nameof(IsChatsEmpty));
            OnPropertyChanged(nameof(HasChats));
            OnPropertyChanged(nameof(ShouldShowEmptyState));
        }

        public Task<List<GaiaProject>> ListMoveProjectsAsync() => _projectsClient.ListAsync(_lifetime.Token);

        public async Task MoveChatAsync(ConversationViewModel chat, GaiaProject? destination)
        {
            if (string.IsNullOrEmpty(chat.Id)) throw new InvalidOperationException("This chat has not been saved.");
            if (chat.ProjectId == destination?.Id) return;

            await _projectsClient.MoveAsync(chat.Id, destination, _lifetime.Token);
            if (_isDisposed) return;

            if (destination != null) _projectNames[destination.Id] = destination.Name;
            var updated = chat.ToDto();
            updated.ProjectId = destination?.Id;
            _eventAggregator.PublishChatUpdated(new ChatUpdatedEvent { Conversation = updated });
        }

        private async Task EditChat(ConversationViewModel? conversation)
        {
            if (conversation == null)
            {
                return;
            }

            var generation = _chatAuthorization?.AuthorizationGeneration;
            var endpoint = _chatEndpoint?.ApiBaseUrl;
            bool SameSession() => !_isDisposed && generation == _chatAuthorization?.AuthorizationGeneration && endpoint == _chatEndpoint?.ApiBaseUrl;

            var edit = await _dialogService.ShowEditChatDialogAsync(conversation.ToDto());
            if (edit == null || !SameSession())
                return;

            try
            {
                var update = edit.ToUpdate();
                var updated = await _conversationService.UpdateConversationAsync(update);
                if (!SameSession())
                    return;

                if (!updated)
                {
                    _appNotificationService.Display("Failed to update chat");
                    return;
                }

                var updatedConversation = ChatSettingsResult.SavedChanges(update);
                conversation.UpdateFromDto(updatedConversation);
                edit.ApplyModelOptions?.Invoke();
                _eventAggregator.PublishChatUpdated(new ChatUpdatedEvent { Conversation = updatedConversation });

                if (SelectedChat?.Id == conversation.Id)
                {
                    SelectedChat = conversation;
                }

                _appNotificationService.Display("Chat updated successfully");
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Error updating chat");
                if (SameSession())
                    _appNotificationService.Display(ex.Message);
            }
        }

        private async Task DeleteChat(ConversationViewModel? conversation)
        {
            if (Chats.Count < 1 || conversation == null)
                return;

            try
            {
                var result = await _dialogService.ShowDeleteDialogAsync(new DeleteConfirmationRequest(
                    "Delete chat?",
                    $"Delete '{conversation.Title}' and its messages? This action cannot be undone."));
                if (result)
                {
                    if (string.IsNullOrWhiteSpace(conversation.Id))
                    {
                        _appNotificationService.Display("This chat has not been saved yet.");
                        return;
                    }

                    var deleted = await _conversationService.DeleteConversationAsync(conversation.Id);
                    if (!deleted)
                    {
                        _appNotificationService.Display("Failed to delete chat");
                        return;
                    }

                    _eventAggregator.PublishConversationDeleted(new ConversationDeletedEvent(conversation.Id));

                    _appNotificationService.Display("Chat deleted successfully");
                }
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Error deleting chat");

                _appNotificationService.Display(ex.Message);
            }
        }

        public async Task DeleteSelectedChat()
        {
            if (SelectedChat == null)
            {
                _appNotificationService.Display("No chat selected to delete");
                return;
            }

            await DeleteChat(SelectedChat);
        }

        public async Task LoadChats()
        {
            var load = ++_loadVersion;
            var start = _changeVersion;
            var generation = _chatAuthorization?.AuthorizationGeneration;
            var endpoint = _chatEndpoint?.ApiBaseUrl;
            IsLoadingChats = !_loaded;
            ChatListLoadFailed = false;

            bool IsCurrent() => !_isDisposed && load == _loadVersion &&
                generation == _chatAuthorization?.AuthorizationGeneration && endpoint == _chatEndpoint?.ApiBaseUrl;

            try
            {
                var conversations = await _conversationService.GetConversationsAsync();

                var assistantIds = conversations
                    .Select(c => c.AssistantId)
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Select(id => id!)
                    .Distinct()
                    .ToList();

                var assistantNames = assistantIds.Count > 0
                    ? await GetAssistantNamesAsync(assistantIds)
                    : new Dictionary<string, string>();

                if (!IsCurrent())
                    return;

                ApplyConversations(conversations, assistantNames, start);
            }
            catch (Exception ex)
            {
                if (!IsCurrent())
                    return;

                ChatListLoadFailed = true;
                _loggerService.Warn($"Chat list unavailable: {ex.GetType().Name}");
            }
            finally
            {
                if (load == _loadVersion)
                    IsLoadingChats = false;
            }

            if (Chats.Any(chat => chat.IsProjectChat))
                await LoadProjectNamesAsync();
        }

        private void ApplyConversations(List<Gaia.Sdk.Contracts.Models.Conversations.Conversation> conversations,
            Dictionary<string, string> assistantNames, int start)
        {
            var current = Chats.ToDictionary(chat => chat.Id!);
            var chatViewModels = conversations.Where(c => !_removed.Contains(c.Id)).DistinctBy(c => c.Id)
                .Select(c =>
                {
                    var assistantName = !string.IsNullOrWhiteSpace(c.AssistantId)
                        && assistantNames.TryGetValue(c.AssistantId, out var name)
                            ? name
                            : null;

                    if (current.Remove(c.Id, out var existing))
                    {
                        if (existing.SummaryVersion == null || c.SummaryVersion >= existing.SummaryVersion)
                            existing.UpdateFromConversation(c, assistantName);
                        return existing;
                    }

                    var row = ConversationViewModel.FromConversation(c, assistantName);
                    row.ResolveProjectName(_projectNames);
                    return row;
                })
                .ToList();
            if (start != _changeVersion)
                chatViewModels.AddRange(current.Values);
            chatViewModels = chatViewModels.OrderByDescending(vm => vm.LastActivityAt ?? vm.CreatedAt)
                .ToList();

            _loaded = true;
            Chats = new ObservableCollection<ConversationViewModel>(chatViewModels);
            if (SelectedChat != null && !Chats.Contains(SelectedChat))
                SelectedChat = null;
            UpdateGroups();
            OnPropertyChanged(nameof(IsChatsEmpty));
            OnPropertyChanged(nameof(HasChats));
            OnPropertyChanged(nameof(ShouldShowEmptyState));
        }

        private async Task LoadProjectNamesAsync()
        {
            if (_loadingProjectNames || _isDisposed) return;
            _loadingProjectNames = true;
            try
            {
                var projects = await _projectsClient.ListAsync(_lifetime.Token);
                if (_isDisposed) return;
                _projectNames = projects.ToDictionary(p => p.Id, p => p.Name);
                foreach (var chat in Chats)
                    chat.ResolveProjectName(_projectNames);
            }
            catch (OperationCanceledException) when (_isDisposed)
            {
                // Closing the page cancels the project name lookup.
            }
            catch (Exception error)
            {
                _loggerService.Warn($"Project names are unavailable: {error.Message}");
            }
            finally
            {
                _loadingProjectNames = false;
            }
        }

        private async Task<Dictionary<string, string>> GetAssistantNamesAsync(IEnumerable<string> assistantIds)
        {
            try
            {
                var requestedIds = assistantIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
                var assistants = await _assistantService.GetAssistantsAsync();
                return assistants
                    .Where(assistant => requestedIds.Contains(assistant.Id))
                    .ToDictionary(assistant => assistant.Id, assistant => assistant.Name, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception error)
            {
                _loggerService.Warn($"Assistant names are unavailable: {error.Message}");
                return new Dictionary<string, string>();
            }
        }

        private static int CompareSortTimestamp(ConversationViewModel left, ConversationViewModel right)
        {
            var leftTimestamp = left.LastActivityAt ?? left.CreatedAt;
            var rightTimestamp = right.LastActivityAt ?? right.CreatedAt;
            return DateTime.Compare(rightTimestamp, leftTimestamp);
        }

        private int DetermineInsertIndex(ConversationViewModel conversation, int? currentIndex)
        {
            var insertIndex = 0;

            for (var index = 0; index < Chats.Count; index++)
            {
                if (currentIndex.HasValue && index == currentIndex.Value)
                {
                    continue;
                }

                if (CompareSortTimestamp(conversation, Chats[index]) < 0)
                {
                    break;
                }

                insertIndex += 1;
            }

            return insertIndex;
        }

        private async Task ShowChatHelp()
        {
            await _dialogService.ShowChatHelpDialogAsync();
        }
    }
}
