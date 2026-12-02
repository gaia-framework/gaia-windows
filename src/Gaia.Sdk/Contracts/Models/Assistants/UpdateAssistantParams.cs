using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Models.Assistants
{
    public sealed class UpdateAssistantParams
    {
        public DelegationSettings? Delegation { get; set; }

        internal bool HasVoiceDelegationMode { get; private set; }

        public string? VoiceDelegationMode
        {
            get;
            set { field = value; HasVoiceDelegationMode = true; }
        }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Name { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Description { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Model { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Instructions { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<AssistantToolReference>? Tools
        {
            get;
            set { field = value; HasTools = true; }
        }

        internal bool HasTools { get; private set; }
    }
}
