using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Gaia.Sdk.Contracts.Models.Conversations
{
    public class CreateConversationParams
    {
        public bool? Fresh { get; set; }

        public string? WorkUpdates { get; set; }

        public DelegationSettings? Delegation { get; set; }

        public string? ProjectId { get; set; }

        public string? Source { get; set; }

        public string? SourceConversationId { get; set; }

        public required string Title { get; set; }

        public string? Model { get; set; }

        public string? Instructions { get; set; }

        public string? AssistantType { get; set; }

        internal bool HasAssistantId { get; private set; }

        public string? AssistantId
        {
            get;
            set { field = value; HasAssistantId = true; }
        }

        public Gaia.Sdk.Contracts.Dto.Chat.ToolReference[]? Tools { get; set; }
    }
}
