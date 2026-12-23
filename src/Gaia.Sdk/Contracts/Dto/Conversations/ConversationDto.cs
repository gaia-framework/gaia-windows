
using Gaia.Sdk.Contracts.Models.Conversations;

namespace Gaia.Sdk.Contracts.Dto.Conversations
{
    public class ConversationDto
    {
        [System.Text.Json.Serialization.JsonIgnore]
        public bool FreshChanged { get; set; }
        [System.Text.Json.Serialization.JsonNumberHandling(System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString)]
        public long? PinRevision { get; set; }

        public DateTimeOffset? PinnedAt { get; set; }
        public bool? MessagePagingSupported { get; set; }

        public bool? Fresh { get; set; }

        public string? WorkUpdates { get; set; }

        [System.Text.Json.Serialization.JsonIgnore]
        public bool WorkUpdatesChanged { get; set; }

        private Gaia.Sdk.Contracts.DelegationSettings? _delegation;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public Gaia.Sdk.Contracts.DelegationSettings? Delegation
        {
            get => _delegation;
            set { _delegation = value; HasDelegation = true; }
        }

        [System.Text.Json.Serialization.JsonIgnore]
        public bool HasDelegation { get; private set; }

        public string Id { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public DateTime? LastActivityAt { get; set; }
        public string? LastActivityType { get; set; }
        public long? SummaryVersion { get; set; }
        public long? LastReadMessageSequence { get; set; }
        public long? LatestMessageSequence { get; set; }
        public bool HasUnread
        {
            get;
            set
            {
                field = value;
                HasUnreadSpecified = true;
            }
        }

        [System.Text.Json.Serialization.JsonIgnore]
        public bool HasUnreadSpecified { get; private set; }

        public string Model { get; set; } = string.Empty;
        private string? _projectId;

        [System.Text.Json.Serialization.JsonIgnore]
        public bool HasProjectId { get; private set; }

        public string? ProjectId
        {
            get => _projectId;
            set
            {
                _projectId = value;
                HasProjectId = true;
            }
        }
        public string? AssistantId { get; set; }
        public string? Instructions { get; set; }
        public Chat.ToolReference[]? Tools { get; set; }
        public string? Source { get; set; }
        public string? SourceConversationId { get; set; }

        public static ConversationDto FromConversation(Conversation conversation)
        {
            return new ConversationDto
            {
                Id = conversation.Id,
                Title = conversation.Title,
                ProjectId = conversation.ProjectId,
                CreatedAt = conversation.Timestamp,
                LastActivityAt = conversation.LastActivityAt,
                LastActivityType = conversation.LastActivityType,
                SummaryVersion = conversation.SummaryVersion,
                PinRevision = conversation.PinRevision,
                PinnedAt = conversation.PinnedAt,
                MessagePagingSupported = conversation.MessagePagingSupported,
                LastReadMessageSequence = conversation.LastReadMessageSequence,
                LatestMessageSequence = conversation.LatestMessageSequence,
                HasUnread = conversation.HasUnread,
                Model = conversation.Model,
                AssistantId = conversation.AssistantId,
                Instructions = conversation.Instructions,
                Fresh = conversation.Fresh,
                WorkUpdates = conversation.WorkUpdates,
                Delegation = conversation.Delegation,
                Tools = conversation.Tools,
                Source = conversation.Source,
                SourceConversationId = conversation.SourceConversationId,
            };
        }
    }

}
