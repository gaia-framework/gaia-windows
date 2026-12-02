using System;
using System.Collections.Generic;

namespace Gaia.Sdk.Contracts.Models.Assistants
{
    public class Assistant
    {
        public DelegationSettings? Delegation { get; set; }

        public string? VoiceDelegationMode { get; set; }

        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Model { get; set; } = string.Empty;
        public string Instructions { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public string? ResolvedInstructions { get; set; }
        public string? InstructionsId { get; set; }
        public DateTime CreatedAt { get; set; }
        public string? ExternalId { get; set; }
        public string? CreatedBy { get; set; }
        public List<AssistantToolReference>? Tools { get; set; }
    }

    public class AssistantToolReference
    {
        public string Name { get; set; } = string.Empty;
    }
}
