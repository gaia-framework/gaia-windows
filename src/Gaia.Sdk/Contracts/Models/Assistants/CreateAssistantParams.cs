using System.Collections.Generic;

namespace Gaia.Sdk.Contracts.Models.Assistants
{
    public class CreateAssistantParams
    {
        public DelegationSettings? Delegation { get; set; }

        public string? VoiceDelegationMode { get; set; }

        public required string Name { get; set; }
        public required string Description { get; set; }
        public required string Model { get; set; }
        public required string Instructions { get; set; }
        public List<AssistantToolReference>? Tools { get; set; }
    }
}
