using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Gaia.Sdk.Contracts.Models.Conversations
{
    public class UpdateConversationParams
    {
        public bool? Fresh { get; set; }

        public string? WorkUpdates { get; set; }

        internal bool HasDelegation { get; private set; }

        public DelegationSettings? Delegation
        {
            get;
            set { field = value; HasDelegation = true; }
        }

        public string Id { get; set; } = string.Empty;
        public string? Title { get; set; }
        public string? Model { get; set; }
        internal bool HasInstructions { get; private set; }

        public string? Instructions
        {
            get;
            set { field = value; HasInstructions = true; }
        }
    }
}
