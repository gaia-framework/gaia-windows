using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Chat;
using GaiaDesktop.Shared.Models.Chat;
using Newtonsoft.Json;
using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace GaiaDesktop.Shared.ViewModels
{
    /// <summary>
    /// A view model for a chat message.
    /// </summary>
    public class ChatMessageViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        private bool _isIdentityCitation;
        public bool IsIdentityCitation
        {
            get => _isIdentityCitation;
            set => SetProperty(ref _isIdentityCitation, value);
        }

        private IReadOnlyList<Subagents.SubagentActivityMessageViewModel> _subagentActivities = [];
        public IReadOnlyList<Subagents.SubagentActivityMessageViewModel> SubagentActivities
        {
            get => _subagentActivities;
            set
            {
                if (_subagentActivities.SequenceEqual(value)) return;
                _subagentActivities = value;
                OnPropertyChanged(nameof(SubagentActivities));
                OnPropertyChanged(nameof(SubagentActivity));
                OnPropertyChanged(nameof(HasSubagentActivity));
            }
        }
        public Subagents.SubagentActivityMessageViewModel? SubagentActivity
        {
            get => _subagentActivities.Count > 0 ? _subagentActivities[0] : null;
            set => SubagentActivities = value == null ? [] : [value];
        }
        public bool HasSubagentActivity => _subagentActivities.Count > 0;
        public long? PersistedSequence { get; set; }

        public ConversationSource[]? ConversationSources
        {
            get;
            set
            {
                if (SetProperty(ref field, value))
                {
                    OnPropertyChanged(nameof(HasConversationSources));
                    OnPropertyChanged(nameof(SourceLabel));
                }
            }
        }

        public bool HasConversationSources => Role == "assistant" && ConversationSources is { Length: > 0 };

        public string SourceLabel
        {
            get
            {
                if (ConversationSources is not { Length: > 0 } sources)
                    return string.Empty;

                return sources.Length == 1
                    ? $"From {SourceCaption(sources[0])}"
                    : $"View {sources.Length} earlier messages";
            }
        }

        public static string SourceCaption(ConversationSource source)
        {
            var date = LocalSourceTime(source)?.ToString("g", System.Globalization.CultureInfo.CurrentCulture);
            return date == null ? source.Title : $"{source.Title} · {date}";
        }

        public static DateTimeOffset? LocalSourceTime(ConversationSource source)
        {
            // Older recall indexes used the Unix epoch for an undated assistant reply.
            if (source.Timestamp is not { } timestamp || timestamp == DateTimeOffset.UnixEpoch || timestamp == default)
                return null;

            return timestamp.ToLocalTime();
        }

        public void ApplyPersistedMetadata(ChatResponseDto dto, bool allowConversationSources = true,
            Func<ConversationSource[], ConversationSource[]?>? filter = null)
        {
            if (!string.IsNullOrWhiteSpace(dto.MessageId))
                Id = dto.MessageId;
            PersistedSequence = dto.Sequence ?? PersistedSequence;
            if (!allowConversationSources)
                ConversationSources = null;
            else if (dto.ConversationSources != null)
                ConversationSources = filter == null ? dto.ConversationSources.ToArray() : filter(dto.ConversationSources);
            if (dto.WebSources != null)
                WebSources = dto.WebSources.Clone();
        }

        private MessageWebSourcesDto? _webSources;
        public MessageWebSourcesDto? WebSources
        {
            get => _webSources;
            set { if (SetProperty(ref _webSources, value)) OnPropertyChanged(nameof(HasWebSources)); }
        }
        public bool HasWebSources => Role == "assistant" && WebSources?.GetDisplayEntries().Count > 0;

        [JsonIgnore, System.Text.Json.Serialization.JsonIgnore]
        public IReadOnlyList<InteractiveAnswerViewModel> Answers { get; private set; } = [];

        private void UpdateAnswers()
        {
            if (Answers.Count == 0 && !_content.Any(Models.Chat.Interactive.AnswerDocument.Completed)) return;
            var answers = Role == "assistant" && !HasVoiceSession && string.IsNullOrEmpty(RealtimeSessionId)
                ? InteractiveAnswerViewModel.Build(_content, ConversationId, Id, Answers) : [];
            if (Answers.SequenceEqual(answers)) return;
            Answers = answers;
            OnPropertyChanged(nameof(Answers));
        }

        private string _id;
        private string? _sourceRunId;
        private RunStatusViewModel? _runStatus;

        public string? SourceRunId
        {
            get => _sourceRunId;
            set => SetProperty(ref _sourceRunId, value);
        }

        public RunStatusViewModel? RunStatus
        {
            get => _runStatus;
            set => SetProperty(ref _runStatus, value);
        }

        private string _conversationId = string.Empty;
        private string _role = string.Empty;
        private ObservableCollection<MessageContentItem> _content = [];
        private readonly ObservableCollection<MessageContentItem> _mediaItems = [];
        private bool _isTransientRunMessage;
        private bool _isAwaitingResponse;
        private bool _isStreamingText;
        private bool _isIncomplete;
        private string _realtimeSessionId = string.Empty;
        private string _realtimeTurnId = string.Empty;
        private string _realtimeEntryId = string.Empty;
        private string _realtimePreviousEntryId = string.Empty;
        private string _realtimeTimelineItemId = string.Empty;
        private string _realtimePreviousItemId = string.Empty;
        private string _realtimeContentItemId = string.Empty;
        private string _realtimeEntryRole = string.Empty;
        private string _realtimeEntryStatus = string.Empty;
        private int? _realtimeEntryIndex;
        private int? _realtimeReceivedSequence;
        private MessageReadAloudState _readAloudState;
        private Action<ChatMessageViewModel>? _copyAction;
        private Action<ChatMessageViewModel>? _useAsPromptAction;
        private Func<ChatMessageViewModel, Task>? _readAloudAction;
        private Action<ChatMessageViewModel>? _stopReadAloudAction;
        private RelayCommand? _copyCommand;
        private RelayCommand? _useAsPromptCommand;
        private AsyncRelayCommand? _readAloudCommand;
        private RelayCommand? _stopReadAloudCommand;
        private ChatMessageVoiceDto? _voice;
        private Func<ChatMessageViewModel, Task>? _voiceHistoryAction;
        private AsyncRelayCommand? _voiceHistoryCommand;

        public ChatMessageVoiceDto? Voice => _voice;

        public bool IsVoiceTaskResult => _voice?.Kind == "task_result";
        public bool HasInlineParentProgress => _content.Any(MessageContentSpacing.HasParentProgress);

        public bool HasVoiceSession => !string.IsNullOrWhiteSpace(_voice?.SessionId);

        public IAsyncRelayCommand VoiceHistoryCommand => _voiceHistoryCommand ??= new AsyncRelayCommand(() => _voiceHistoryAction?.Invoke(this) ?? Task.CompletedTask, () => HasVoiceSession && _voiceHistoryAction != null);

        // Properties specific to certain message types
        // Possibly move to a subclass later on
        private string _errorMessage = string.Empty;
        private string _errorCode = "ai_execution_failed";
        private bool _errorRetryable;
        private string? _errorRunId;

        public ChatMessageViewModel()
        {
            _id = Guid.NewGuid().ToString();
            AttachContentNotifications(_content);
        }

        public ChatMessageViewModel(ChatMessageDto dto)
        {
            _id = dto.Id;
            _sourceRunId = dto.RunId;
            WebSources = dto.WebSources?.Clone();
            ConversationSources = dto.ConversationSources?.ToArray();
            PersistedSequence = dto.Sequence;
            _conversationId = dto.ConversationId;
            _role = dto.Role;
            _content = new ObservableCollection<MessageContentItem>(dto.Content);
            AttachContentNotifications(_content);
            ApplyRealtimeMetadata(dto);
            UpdateAnswers();
        }

        public string Id
        {
            get => _id;
            set
            {
                if (SetProperty(ref _id, value)) UpdateAnswers();
            }
        }

        public virtual bool IsTimelineVisible => true;

        public bool HasMessageBody => Role != "run-status" && !(HasCompanion && IsAwaitingResponse);

        public string ConversationId
        {
            get => _conversationId;
            set => SetProperty(ref _conversationId, value);
        }

        public string Role
        {
            get => _role;

            set
            {
                if (SetProperty(ref _role, value))
                {
                    OnPropertyChanged(nameof(IsUser));
                    OnPropertyChanged(nameof(CanReadAloud));
                    NotifyMessageActionCanExecuteChanged();
                }
            }
        }

        public ObservableCollection<MessageContentItem> Content
        {
            get => _content;

            set
            {
                if (ReferenceEquals(_content, value))
                {
                    return;
                }

                DetachContentNotifications(_content);

                if (SetProperty(ref _content, value))
                {
                    AttachContentNotifications(_content);
                    UpdateAnswers();
                    OnTextContentChanged();
                }
            }
        }

        public string ErrorMessage
        {
            get => _errorMessage;

            set
            {
                if (SetProperty(ref _errorMessage, value))
                {
                    OnPropertyChanged(nameof(IsErrorMessage));
                    OnPropertyChanged(nameof(CanShowTextActions));
                    OnPropertyChanged(nameof(CanReadAloud));
                    NotifyMessageActionCanExecuteChanged();
                }
            }
        }

        public string RealtimeSessionId
        {
            get => _realtimeSessionId;
            set
            {
                if (SetProperty(ref _realtimeSessionId, value)) UpdateAnswers();
            }
        }

        [JsonIgnore]
        public string ErrorCode
        {
            get => _errorCode;
            set => SetProperty(ref _errorCode, value);
        }

        [JsonIgnore]
        public bool ErrorRetryable
        {
            get => _errorRetryable;
            set => SetProperty(ref _errorRetryable, value);
        }

        [JsonIgnore]
        public string? ErrorRunId
        {
            get => _errorRunId;
            set => SetProperty(ref _errorRunId, value);
        }

        public string RealtimeTurnId
        {
            get => _realtimeTurnId;
            set => SetProperty(ref _realtimeTurnId, value);
        }

        public string RealtimeEntryId
        {
            get => _realtimeEntryId;
            set => SetProperty(ref _realtimeEntryId, value);
        }

        public string RealtimePreviousEntryId
        {
            get => _realtimePreviousEntryId;
            set => SetProperty(ref _realtimePreviousEntryId, value);
        }

        public string RealtimeTimelineItemId
        {
            get => _realtimeTimelineItemId;
            set => SetProperty(ref _realtimeTimelineItemId, value);
        }

        public string RealtimePreviousItemId
        {
            get => _realtimePreviousItemId;
            set => SetProperty(ref _realtimePreviousItemId, value);
        }

        public string RealtimeContentItemId
        {
            get => _realtimeContentItemId;
            set => SetProperty(ref _realtimeContentItemId, value);
        }

        public string RealtimeEntryRole
        {
            get => _realtimeEntryRole;
            set => SetProperty(ref _realtimeEntryRole, value);
        }

        public string RealtimeEntryStatus
        {
            get => _realtimeEntryStatus;
            set => SetProperty(ref _realtimeEntryStatus, value);
        }

        public int? RealtimeEntryIndex
        {
            get => _realtimeEntryIndex;
            set => SetProperty(ref _realtimeEntryIndex, value);
        }

        public int? RealtimeReceivedSequence
        {
            get => _realtimeReceivedSequence;
            set => SetProperty(ref _realtimeReceivedSequence, value);
        }

        [JsonIgnore]
        public bool IsTransientRunMessage
        {
            get => _isTransientRunMessage;
            set => SetProperty(ref _isTransientRunMessage, value);
        }

        [JsonIgnore]
        public bool IsStreamingText
        {
            get => _isStreamingText;
            internal set => SetProperty(ref _isStreamingText, value);
        }

        private bool _hasCompanion;

        [JsonIgnore]
        public bool HasCompanion
        {
            get => _hasCompanion;
            set
            {
                if (SetProperty(ref _hasCompanion, value))
                {
                    OnPropertyChanged(nameof(ShowTyping));
                    OnPropertyChanged(nameof(HasMessageBody));
                }
            }
        }

        [JsonIgnore]
        public bool ShowTyping => IsAwaitingResponse && !HasCompanion;

        [JsonIgnore]
        public bool IsAwaitingResponse
        {
            get => _isAwaitingResponse;

            set
            {
                if (SetProperty(ref _isAwaitingResponse, value))
                {
                    OnPropertyChanged(nameof(ShowTyping));
                    OnPropertyChanged(nameof(HasMessageBody));
                    OnPropertyChanged(nameof(CanShowTextActions));
                    OnPropertyChanged(nameof(CanReadAloud));
                    NotifyMessageActionCanExecuteChanged();
                }
            }
        }

        [JsonIgnore]
        public bool IsIncomplete
        {
            get => _isIncomplete;
            set => SetProperty(ref _isIncomplete, value);
        }

        [JsonIgnore]
        public bool IsUser => Role == "user";

        [JsonIgnore]
        public virtual bool IsImageMessage => HasMedia;

        [JsonIgnore]
        public bool IsErrorMessage => !string.IsNullOrEmpty(ErrorMessage);

        [JsonIgnore]
        public bool HasTextContent => !string.IsNullOrWhiteSpace(ChatContentText.CombineText(_content));

        [JsonIgnore]
        public bool CanShowTextActions => HasTextContent && !IsAwaitingResponse && !IsErrorMessage;

        [JsonIgnore]
        public bool CanReadAloud => !IsUser && CanShowTextActions;

        [JsonIgnore]
        public MessageReadAloudState ReadAloudState
        {
            get => _readAloudState;

            set
            {
                if (SetProperty(ref _readAloudState, value))
                {
                    OnPropertyChanged(nameof(IsReadAloudIdle));
                    OnPropertyChanged(nameof(IsReadAloudSynthesizing));
                    OnPropertyChanged(nameof(IsReadAloudPlaying));
                    NotifyMessageActionCanExecuteChanged();
                }
            }
        }

        [JsonIgnore]
        public bool IsReadAloudIdle => ReadAloudState == MessageReadAloudState.Idle;

        [JsonIgnore]
        public bool IsReadAloudSynthesizing => ReadAloudState == MessageReadAloudState.Synthesizing;

        [JsonIgnore]
        public bool IsReadAloudPlaying => ReadAloudState == MessageReadAloudState.Playing;

        [JsonIgnore]
        public IRelayCommand CopyCommand => _copyCommand ??= new RelayCommand(() => _copyAction?.Invoke(this), () => CanShowTextActions && _copyAction != null);

        [JsonIgnore]
        public IRelayCommand UseAsPromptCommand => _useAsPromptCommand ??= new RelayCommand(() => _useAsPromptAction?.Invoke(this), () => CanShowTextActions && _useAsPromptAction != null);

        [JsonIgnore]
        public IAsyncRelayCommand ReadAloudCommand => _readAloudCommand ??= new AsyncRelayCommand(() => _readAloudAction?.Invoke(this) ?? Task.CompletedTask, () => IsReadAloudIdle && CanReadAloud && _readAloudAction != null);

        [JsonIgnore]
        public IRelayCommand StopReadAloudCommand => _stopReadAloudCommand ??= new RelayCommand(() => _stopReadAloudAction?.Invoke(this), () => !IsReadAloudIdle && _stopReadAloudAction != null);

        [JsonIgnore]
        public string FormattedTextContent => _content?.Where(c => c.Type == "text").Select(c => c.Text).Aggregate((a, b) => a + "\n" + b) ?? string.Empty;

        /// <summary>
                /// Extracts image URLs for UI binding.
                /// </summary>
                [JsonIgnore]
        public List<string> ImageUrls => _content?.Where(c => c.Type == "image" && !string.IsNullOrWhiteSpace(c.Url)).Select(c => c.Url!).ToList() ?? new List<string>();

        /// <summary>
                /// Returns true if the message contains images.
                /// </summary>
                [JsonIgnore]
        public bool HasImages => _content.Any(item => item.Type == "image");

        [JsonIgnore]
        public IReadOnlyList<MessageContentItem> MediaItems => _mediaItems;

        [JsonIgnore]
        public bool HasMedia => MediaItems.Count > 0;

        public void UpdateFromDto(ChatMessageDto dto)
        {
            PersistedSequence = dto.Sequence;
            ConversationSources = dto.ConversationSources?.ToArray();
            WebSources = dto.WebSources?.Clone() ?? (Id == dto.Id ? WebSources : null);
            IsStreamingText = false;
            SourceRunId = dto.RunId;
            _id = dto.Id;
            _conversationId = dto.ConversationId;
            Role = dto.Role;
            ApplyRealtimeMetadata(dto);
            Content = new ObservableCollection<MessageContentItem>(dto.Content);
            ErrorMessage = (dto as ChatErrorMessageDto)?.ErrorMessage ?? string.Empty;

            if (dto is ChatErrorMessageDto error)
            {
                _errorCode = error.ErrorCode;
                _errorRetryable = error.ErrorRetryable;
                _errorRunId = error.RunId;
            }
        }

        public void UpdateFromDto(ChatResponseDto dto)
        {
            ApplyPersistedMetadata(dto);
            IsStreamingText = false;
            SourceRunId = dto.RunId ?? SourceRunId;
            Role = dto.Role;
            Content = new ObservableCollection<MessageContentItem>(dto.Content);
        }

        public void ConfigureMessageActions(
            Action<ChatMessageViewModel> copyAction,
            Action<ChatMessageViewModel> useAsPromptAction,
            Func<ChatMessageViewModel, Task> readAloudAction,
            Action<ChatMessageViewModel> stopReadAloudAction)
        {
            ArgumentNullException.ThrowIfNull(copyAction);
            ArgumentNullException.ThrowIfNull(useAsPromptAction);
            ArgumentNullException.ThrowIfNull(readAloudAction);
            ArgumentNullException.ThrowIfNull(stopReadAloudAction);
            _copyAction = copyAction;
            _useAsPromptAction = useAsPromptAction;
            _readAloudAction = readAloudAction;
            _stopReadAloudAction = stopReadAloudAction;
            NotifyMessageActionCanExecuteChanged();
        }

        public void ConfigureVoiceHistory(Func<ChatMessageViewModel, Task> action)
        {
            _voiceHistoryAction = action;
            _voiceHistoryCommand?.NotifyCanExecuteChanged();
        }

        public void ApplyRealtimeMetadata(ChatMessageDto dto)
        {
            if (dto.Voice != null)
            {
                _voice = dto.Voice;
                OnPropertyChanged(nameof(Voice));
                OnPropertyChanged(nameof(IsVoiceTaskResult));
                OnPropertyChanged(nameof(HasVoiceSession));
                _voiceHistoryCommand?.NotifyCanExecuteChanged();
                if (Answers.Count > 0) UpdateAnswers();
            }

            var source = dto.Realtime?.Source;

            if (source == null)
            {
                return;
            }

            _realtimeSessionId = source.SessionId ?? _realtimeSessionId;
            _realtimeTurnId = source.TurnId ?? _realtimeTurnId;
            _realtimeEntryId = source.EntryId ?? _realtimeEntryId;
            _realtimeTimelineItemId = source.TimelineItemId ?? _realtimeTimelineItemId;
            _realtimeContentItemId = source.ContentItemId ?? _realtimeContentItemId;
            _realtimeEntryRole = dto.Role;
            if (Answers.Count > 0) UpdateAnswers();
        }

        private void OnTextContentChanged()
        {
            MessageContentSpacing.ApplyChat(_content);
            OnPropertyChanged(nameof(HasInlineParentProgress));
            OnPropertyChanged(nameof(FormattedTextContent));
            OnPropertyChanged(nameof(HasTextContent));
            OnPropertyChanged(nameof(CanShowTextActions));
            OnPropertyChanged(nameof(CanReadAloud));
            NotifyMessageActionCanExecuteChanged();
        }

        private void NotifyMessageActionCanExecuteChanged()
        {
            _copyCommand?.NotifyCanExecuteChanged();
            _useAsPromptCommand?.NotifyCanExecuteChanged();
            _readAloudCommand?.NotifyCanExecuteChanged();
            _stopReadAloudCommand?.NotifyCanExecuteChanged();
        }

        private void AttachContentNotifications(ObservableCollection<MessageContentItem> content)
        {
            content.CollectionChanged += Content_CollectionChanged;

            foreach (var item in content)
            {
                item.PropertyChanged += ContentItem_PropertyChanged;
            }

            MessageContentSpacing.ApplyChat(content);
            SynchronizeMediaItems();
        }

        private void DetachContentNotifications(ObservableCollection<MessageContentItem> content)
        {
            content.CollectionChanged -= Content_CollectionChanged;

            foreach (var item in content)
            {
                item.PropertyChanged -= ContentItem_PropertyChanged;
            }
        }

        private void Content_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.OldItems != null)
            {
                foreach (MessageContentItem item in e.OldItems)
                {
                    item.PropertyChanged -= ContentItem_PropertyChanged;
                }
            }

            if (e.NewItems != null)
            {
                foreach (MessageContentItem item in e.NewItems)
                {
                    item.PropertyChanged += ContentItem_PropertyChanged;
                }
            }

            UpdateAnswers();
            OnTextContentChanged();
            SynchronizeMediaItems();
        }

        private void SynchronizeMediaItems()
        {
            var incoming = _content
                .Where(item => item.Type is "image" or "audio" or "video" or "document" or "file")
                .DistinctBy(item => !string.IsNullOrWhiteSpace(item.MediaId) ? $"{item.Type}:{item.MediaId}" : (object)item)
                .ToList();

            for (var index = 0; index < incoming.Count; index++)
            {
                var candidate = incoming[index];
                var current = _mediaItems.FirstOrDefault(item => MatchesMedia(item, candidate));

                if (current == null)
                    _mediaItems.Insert(index, candidate);
                else
                {
                    var oldIndex = _mediaItems.IndexOf(current);

                    if (oldIndex != index)
                        _mediaItems.Move(oldIndex, index);

                    UpdateMediaItem(current, candidate);
                }
            }

            while (_mediaItems.Count > incoming.Count)
                _mediaItems.RemoveAt(_mediaItems.Count - 1);

            OnPropertyChanged(nameof(HasMedia));
            OnPropertyChanged(nameof(HasImages));
            OnPropertyChanged(nameof(IsImageMessage));
            OnPropertyChanged(nameof(ImageUrls));
        }

        private static bool MatchesMedia(MessageContentItem current, MessageContentItem candidate)
        {
            if (ReferenceEquals(current, candidate))
                return true;

            if (current.Type != candidate.Type)
                return false;

            // A provisional item may gain a saved ID, but two different saved IDs never match.
            if (!string.IsNullOrWhiteSpace(current.MediaId) && !string.IsNullOrWhiteSpace(candidate.MediaId))
                return current.MediaId == candidate.MediaId;

            return !string.IsNullOrWhiteSpace(candidate.ContentItemId) && current.ContentItemId == candidate.ContentItemId;
        }

        private static void UpdateMediaItem(MessageContentItem current, MessageContentItem candidate)
        {
            current.MediaId = candidate.MediaId ?? current.MediaId;
            current.ContentItemId = candidate.ContentItemId ?? current.ContentItemId;
            current.Url = candidate.Url ?? current.Url;
            current.UrlExpiresAt = candidate.UrlExpiresAt ?? current.UrlExpiresAt;
            current.EditSelection = candidate.EditSelection;
            current.FileName = candidate.FileName ?? current.FileName;
            current.MimeType = candidate.MimeType ?? current.MimeType;
            current.FileSize = candidate.FileSize ?? current.FileSize;
        }

        private void ContentItem_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (string.IsNullOrEmpty(e.PropertyName) && sender is MessageContentItem { Type: "tool_invocation" })
                UpdateAnswers();
            if (e.PropertyName is nameof(MessageContentItem.Text) or nameof(MessageContentItem.Type) or nameof(MessageContentItem.ContentItemId))
            {
                OnTextContentChanged();
            }
        }
    }
}
