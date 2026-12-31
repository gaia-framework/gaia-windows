using Gaia.Sdk.Contracts;
using Gaia.Sdk.Contracts.Dto.Conversations;
using Gaia.Sdk.Contracts.Models.Conversations;

namespace GaiaDesktop.Shared.ViewModels
{
    public class ConversationViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        private const string UnavailableAssistantName = "Unavailable assistant";

        private string _title = string.Empty;
        private string _model = string.Empty;
        private string _instructions = string.Empty;
        private DateTime _createdAt;
        private DateTime? _lastActivityAt;
        private string _lastActivityType = string.Empty;
        private long? _summaryVersion;
        private long? _lastReadMessageSequence;
        private long? _latestMessageSequence;
        private bool _hasUnread;
        private string? _id;
        private string _source = string.Empty;
        private string _sourceConversationId = string.Empty;

        // Assistant names are resolved separately because conversations store only the assistant ID.
        private string _assistantName = string.Empty;

        private string _assistantId = string.Empty;

        public bool? Fresh
        {
            get;
            set
            {
                if (SetProperty(ref field, value))
                    OnPropertyChanged(nameof(IsFresh));
            }
        }

        public bool IsFresh => Fresh == true;
        public bool? MessagePagingSupported { get; private set; }

        public long? PinRevision
        {
            get;
            private set
            {
                if (SetProperty(ref field, value))
                    OnPinEligibilityChanged();
            }
        }

        public DateTimeOffset? PinnedAt
        {
            get;
            private set
            {
                if (SetProperty(ref field, value))
                {
                    OnPropertyChanged(nameof(IsPinned));
                    OnPropertyChanged(nameof(PinLabel));
                }
            }
        }

        public bool PinPending
        {
            get;
            internal set
            {
                if (SetProperty(ref field, value))
                {
                    OnPropertyChanged(nameof(CanChangePin));
                    OnPropertyChanged(nameof(PinLabel));
                }
            }
        }

        public bool CanPin => PinRevision.HasValue && Source is not ("subagent" or "worker");
        public bool IsPinned => CanPin && PinnedAt.HasValue;
        public bool CanChangePin => CanPin && !PinPending;
        public string PinLabel
        {
            get
            {
                if (PinPending)
                    return "Saving…";

                if (IsPinned)
                    return "Unpin chat";

                return "Pin chat";
            }
        }

        private void OnPinEligibilityChanged()
        {
            OnPropertyChanged(nameof(CanPin));
            OnPropertyChanged(nameof(CanChangePin));
            OnPropertyChanged(nameof(IsPinned));
            OnPropertyChanged(nameof(PinLabel));
        }

        public string? WorkUpdates { get; set; }
        private Gaia.Sdk.Contracts.DelegationSettings? _delegation;
        public Gaia.Sdk.Contracts.DelegationSettings? Delegation
        {
            get => _delegation;
            set { SetProperty(ref _delegation, value); OnPropertyChanged(nameof(DelegationEnabled)); }
        }
        public bool DelegationEnabled
        {
            get => Delegation?.Enabled == true;
            set => Delegation = new() { Enabled = value };
        }

        public ConversationViewModel() { }

        public string? Id
        {
            get => _id;
            set => SetProperty(ref _id, value);
        }

        private string? _projectId;
        private string? _projectName;

        public string? ProjectId
        {
            get => _projectId;
            internal set
            {
                if (SetProperty(ref _projectId, value))
                {
                    _projectName = null;
                    OnPropertyChanged(nameof(IsProjectChat));
                    OnPropertyChanged(nameof(ListSubtitle));
                }
            }
        }

        public bool IsProjectChat => !string.IsNullOrWhiteSpace(ProjectId);
        public string ListSubtitle => IsProjectChat ? _projectName ?? "Project" : Model;

        public void ResolveProjectName(IReadOnlyDictionary<string, string> names)
        {
            var name = ProjectId != null && names.TryGetValue(ProjectId, out var value) ? value : null;
            if (_projectName == name) return;
            _projectName = name;
            OnPropertyChanged(nameof(ListSubtitle));
        }

        public string Title
        {
            get => _title;
            set
            {
                if (SetProperty(ref _title, value ?? string.Empty))
                {
                    OnPropertyChanged(nameof(DisplayTitle));
                    OnPropertyChanged(nameof(ActionsLabel));
                }
            }
        }

        // Numbers belong to the list only. Edits and API requests keep the saved title.
        private int? _titleNumber;
        private DateTime? _distinctiveActivity;

        public string TitleSuffix => _titleNumber.HasValue ? $" ({_titleNumber})" : string.Empty;
        public string DisplayTitle => Title + TitleSuffix;

        public string ActivityHint => _distinctiveActivity?.ToLocalTime()
            .ToString("g", System.Globalization.CultureInfo.CurrentCulture) ?? string.Empty;

        public string ActionsLabel => _distinctiveActivity.HasValue
            ? $"Actions for {DisplayTitle}, {ActivityHint}"
            : $"Actions for {DisplayTitle}";

        internal void SetTitleNumber(int? number)
        {
            var renamed = SetProperty(ref _titleNumber, number, nameof(TitleSuffix));
            if (renamed)
                OnPropertyChanged(nameof(DisplayTitle));

            var timestamp = LastActivityAt ?? CreatedAt;
            DateTime? activity = number.HasValue && timestamp != default ? timestamp : null;
            if (SetProperty(ref _distinctiveActivity, activity, nameof(ActivityHint)) || renamed)
                OnPropertyChanged(nameof(ActionsLabel));
        }

        public string Model
        {
            get => _model;
            set
            {
                if (SetProperty(ref _model, value) && !IsProjectChat)
                    OnPropertyChanged(nameof(ListSubtitle));
            }
        }

        public string Instructions
        {
            get => _instructions;
            set => SetProperty(ref _instructions, value);
        }

        public DateTime CreatedAt
        {
            get => _createdAt;
            set => SetProperty(ref _createdAt, value);
        }

        public DateTime? LastActivityAt
        {
            get => _lastActivityAt;
            set => SetProperty(ref _lastActivityAt, value);
        }

        public string LastActivityType
        {
            get => _lastActivityType;
            set => SetProperty(ref _lastActivityType, value);
        }

        public long? SummaryVersion
        {
            get => _summaryVersion;
            set => SetProperty(ref _summaryVersion, value);
        }

        public long? LastReadMessageSequence
        {
            get => _lastReadMessageSequence;
            set => SetProperty(ref _lastReadMessageSequence, value);
        }

        public long? LatestMessageSequence
        {
            get => _latestMessageSequence;
            set => SetProperty(ref _latestMessageSequence, value);
        }

        public bool HasUnread
        {
            get => _hasUnread;
            set => SetProperty(ref _hasUnread, value);
        }

        public string Source
        {
            get => _source;
            set
            {
                if (SetProperty(ref _source, value))
                    OnPinEligibilityChanged();
            }
        }

        public string SourceConversationId
        {
            get => _sourceConversationId;
            set => SetProperty(ref _sourceConversationId, value);
        }

        public string AssistantId
        {
            get => _assistantId;
            set => SetProperty(ref _assistantId, value);
        }

        public string AssistantName
        {
            get => _assistantName;
            set => SetProperty(ref _assistantName, value);
        }

        /// <summary>
        /// Converts a `Conversation` object into a `ConversationViewModel`.
        /// </summary>
        public static ConversationViewModel FromConversation(Conversation conversation, string? assistantName = null)
        {
            var normalizedAssistantId = conversation.AssistantId ?? string.Empty;
            var viewModel = new ConversationViewModel
            {
                Id = conversation.Id,
                ProjectId = conversation.ProjectId,
                Title = conversation.Title,
                Model = conversation.Model,
                Fresh = conversation.Fresh,
                WorkUpdates = conversation.WorkUpdates,
                Delegation = conversation.Delegation,
                Instructions = conversation.Instructions ?? string.Empty,
                CreatedAt = conversation.Timestamp,
                LastActivityAt = conversation.LastActivityAt,
                LastActivityType = conversation.LastActivityType ?? string.Empty,
                SummaryVersion = conversation.SummaryVersion,
                PinnedAt = conversation.PinnedAt,
                PinRevision = conversation.PinRevision,
                MessagePagingSupported = conversation.MessagePagingSupported,
                LastReadMessageSequence = conversation.LastReadMessageSequence,
                LatestMessageSequence = conversation.LatestMessageSequence,
                HasUnread = conversation.HasUnread,
                Source = conversation.Source ?? string.Empty,
                SourceConversationId = conversation.SourceConversationId ?? string.Empty,

                AssistantId = normalizedAssistantId,
                AssistantName = ResolveAssistantName(normalizedAssistantId, assistantName),
            };

            return viewModel;

        }

        public void UpdateFromConversation(Conversation conversation, string? assistantName = null)
        {
            var previousAssistantId = AssistantId;
            var normalizedAssistantId = conversation.AssistantId ?? string.Empty;
            Id = conversation.Id;
            ProjectId = conversation.ProjectId;
            Title = conversation.Title;
            Model = conversation.Model;
            Fresh = conversation.Fresh;
            WorkUpdates = conversation.WorkUpdates;
            Delegation = conversation.Delegation;
            Instructions = conversation.Instructions ?? string.Empty;
            CreatedAt = conversation.Timestamp;
            LastActivityAt = conversation.LastActivityAt;
            LastActivityType = conversation.LastActivityType ?? string.Empty;
            SummaryVersion = conversation.SummaryVersion;
            UpdateCapabilities(conversation.PinRevision, conversation.PinnedAt, conversation.MessagePagingSupported, fullList: true);
            LastReadMessageSequence = conversation.LastReadMessageSequence;
            LatestMessageSequence = conversation.LatestMessageSequence;
            HasUnread = conversation.HasUnread;
            Source = conversation.Source ?? string.Empty;
            SourceConversationId = conversation.SourceConversationId ?? string.Empty;
            AssistantId = normalizedAssistantId;

            if (string.IsNullOrWhiteSpace(normalizedAssistantId))
            {
                AssistantName = string.Empty;
            }
            else if (!string.IsNullOrWhiteSpace(assistantName))
            {
                AssistantName = assistantName;
            }
            else if (!string.Equals(previousAssistantId, normalizedAssistantId, StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(AssistantName))
            {
                AssistantName = UnavailableAssistantName;
            }
        }

        private static string ResolveAssistantName(string assistantId, string? assistantName)
        {
            if (string.IsNullOrWhiteSpace(assistantId))
            {
                return string.Empty;
            }

            return string.IsNullOrWhiteSpace(assistantName)
                ? UnavailableAssistantName
                : assistantName;
        }

        public ConversationDto ToDto()
        {
            return new ConversationDto
            {
                Id = this.Id ?? string.Empty,
                ProjectId = ProjectId,
                Title = this.Title,
                CreatedAt = this.CreatedAt,
                LastActivityAt = this.LastActivityAt,
                LastActivityType = this.LastActivityType,
                SummaryVersion = this.SummaryVersion,
                PinnedAt = PinnedAt,
                PinRevision = PinRevision,
                MessagePagingSupported = MessagePagingSupported,
                LastReadMessageSequence = this.LastReadMessageSequence,
                LatestMessageSequence = this.LatestMessageSequence,
                HasUnread = this.HasUnread,
                Model = this.Model,
                Fresh = this.Fresh,
                WorkUpdates = this.WorkUpdates,
                Delegation = this.Delegation,
                Instructions = this.Instructions,
                AssistantId = this.AssistantId,
                Source = this.Source,
                SourceConversationId = this.SourceConversationId,
            };
        }

        public static ConversationViewModel FromDto(ConversationDto dto)
        {
            return new ConversationViewModel
            {
                Id = dto.Id ?? string.Empty,
                ProjectId = dto.ProjectId,
                Title = dto.Title ?? string.Empty,
                CreatedAt = dto.CreatedAt,
                LastActivityAt = dto.LastActivityAt,
                LastActivityType = dto.LastActivityType ?? string.Empty,
                SummaryVersion = dto.SummaryVersion,
                PinnedAt = dto.PinnedAt,
                PinRevision = dto.PinRevision,
                MessagePagingSupported = dto.MessagePagingSupported,
                LastReadMessageSequence = dto.LastReadMessageSequence,
                LatestMessageSequence = dto.LatestMessageSequence,
                HasUnread = dto.HasUnread,
                Instructions = dto.Instructions ?? string.Empty,
                Model = dto.Model ?? string.Empty,
                Fresh = dto.Fresh,
                WorkUpdates = dto.WorkUpdates,
                Delegation = dto.Delegation,
                AssistantId = dto.AssistantId ?? string.Empty,
                Source = dto.Source ?? string.Empty,
                SourceConversationId = dto.SourceConversationId ?? string.Empty,
            };
        }

        private void UpdateCapabilities(long? revision, DateTimeOffset? pinnedAt, bool? paging, bool fullList = false)
        {
            // List rows and summaries carrying paging metadata advertise the current rollout.
            // A partial title or read-state change, however, may omit both fields.
            var authoritative = fullList || paging.HasValue;
            if (revision >= (PinRevision ?? 0) || (authoritative && revision == null))
            {
                PinRevision = revision;
                PinnedAt = revision.HasValue ? pinnedAt : null;
            }

            if (authoritative)
                MessagePagingSupported = paging;
        }

        public void UpdateFromDto(ConversationDto dto)
        {
            UpdateCapabilities(dto.PinRevision, dto.PinnedAt, dto.MessagePagingSupported);
            UpdateSettings(dto);
            UpdateSummary(dto);
            UpdateReadState(dto);
            UpdateAssistantAndSource(dto);
        }

        private void UpdateSettings(ConversationDto dto)
        {
            if (dto.HasProjectId)
                ProjectId = dto.ProjectId;

            if (dto.Fresh.HasValue)
                Fresh = dto.Fresh;

            if (dto.WorkUpdates != null)
                WorkUpdates = dto.WorkUpdates;

            if (dto.HasDelegation)
                Delegation = dto.Delegation;
        }

        private void UpdateSummary(ConversationDto dto)
        {
            if (!string.IsNullOrWhiteSpace(dto.Id))
            {
                Id = dto.Id;
            }

            if (!string.IsNullOrWhiteSpace(dto.Title))
            {
                Title = dto.Title;
            }

            if (dto.CreatedAt != default)
            {
                CreatedAt = dto.CreatedAt;
            }

            if (dto.LastActivityAt.HasValue
                && (!LastActivityAt.HasValue || dto.LastActivityAt.Value >= LastActivityAt.Value))
            {
                LastActivityAt = dto.LastActivityAt;
            }

            if (!string.IsNullOrWhiteSpace(dto.LastActivityType))
            {
                LastActivityType = dto.LastActivityType;
            }

            if (dto.SummaryVersion.HasValue
                && (!SummaryVersion.HasValue || dto.SummaryVersion.Value >= SummaryVersion.Value))
            {
                SummaryVersion = dto.SummaryVersion;
            }
        }

        private void UpdateReadState(ConversationDto dto)
        {
            if (dto.LastReadMessageSequence.HasValue)
            {
                LastReadMessageSequence = Math.Max(LastReadMessageSequence ?? 0, dto.LastReadMessageSequence.Value);
            }

            if (dto.LatestMessageSequence.HasValue)
            {
                LatestMessageSequence = Math.Max(LatestMessageSequence ?? 0, dto.LatestMessageSequence.Value);
            }

            if (dto.HasUnreadSpecified || dto.LatestMessageSequence.HasValue || dto.LastReadMessageSequence.HasValue)
            {
                if (LatestMessageSequence.HasValue)
                    HasUnread = LatestMessageSequence.Value > (LastReadMessageSequence ?? 0);
                else if (dto.HasUnreadSpecified)
                    HasUnread = dto.HasUnread;
            }
        }

        private void UpdateAssistantAndSource(ConversationDto dto)
        {
            if (dto.Instructions != null)
            {
                Instructions = dto.Instructions;
            }

            if (!string.IsNullOrWhiteSpace(dto.Model))
            {
                Model = dto.Model;
            }

            if (dto.AssistantId != null)
            {
                AssistantId = dto.AssistantId;
            }

            if (dto.Source != null)
            {
                Source = dto.Source;
            }

            if (dto.SourceConversationId != null)
            {
                SourceConversationId = dto.SourceConversationId;
            }
        }
    }
}
