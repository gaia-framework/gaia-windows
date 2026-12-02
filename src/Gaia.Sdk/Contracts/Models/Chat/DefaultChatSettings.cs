using System;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Models.Chat
{
    public class DefaultChatSettings
    {
        public double? Temperature { get; set; }
        public int? MaxTokens { get; set; }
        public double? TopP { get; set; }
        public double? FrequencyPenalty { get; set; }
        public double? PresencePenalty { get; set; }
        public string? ReasoningEffort { get; set; }

        [JsonIgnore]
        public bool HasOverrides => Temperature.HasValue
            || MaxTokens.HasValue
            || TopP.HasValue
            || FrequencyPenalty.HasValue
            || PresencePenalty.HasValue
            || !string.IsNullOrWhiteSpace(ReasoningEffort);
    }
}
