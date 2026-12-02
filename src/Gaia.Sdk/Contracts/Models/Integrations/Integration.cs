using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace Gaia.Sdk.Contracts.Models.Integrations
{
    public class Integration
    {
        [JsonPropertyName("provider")]
        public string Provider { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("description")]
        public string Description { get; set; } = string.Empty;

        [JsonPropertyName("enabled")]
        public bool Enabled { get; set; }

        [JsonPropertyName("providerAccountUsername")]
        public string AccountUsername { get; set; } = string.Empty;

        // Decode old server payloads without emitting legacy names. Canonical values win.
        [JsonPropertyName("accountUsername")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? LegacyAccountUsername
        {
            get => null; set
            {
                if (string.IsNullOrEmpty(AccountUsername))
                    AccountUsername = value ?? string.Empty;
            }
        }

        [JsonPropertyName("accountId")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? LegacyAccountId
        {
            get => null; set
            {
                if (string.IsNullOrEmpty(AccountId))
                    AccountId = value ?? string.Empty;
            }
        }

        [JsonPropertyName("supportsOAuthFlow")]
        public bool? SupportsOAuthFlow { get; set; }

        [JsonPropertyName("supportsAppOAuthFlow")]
        public bool? SupportsAppOAuthFlow { get; set; }

        [JsonPropertyName("supportsAppInstallationLink")]
        public bool? SupportsAppInstallationLink { get; set; }

        [JsonPropertyName("capabilities")]
        public List<IntegrationCapability> Capabilities { get; set; } = [];

        [JsonPropertyName("connectedAt")]
        public string ConnectedAt { get; set; } = string.Empty;

        [JsonPropertyName("scopes")]
        public string[] Scopes { get; set; } = [];

        [JsonPropertyName("providerAccountId")]
        public string AccountId { get; set; } = string.Empty;

        [JsonPropertyName("isPrimary")]
        public bool IsPrimary { get; set; }

        [JsonPropertyName("authType")]
        public string AuthType { get; set; } = string.Empty;

        [JsonPropertyName("metadata")]
        public Dictionary<string, object> Metadata { get; set; } = [];
    }

    public class IntegrationsResponse
    {
        [JsonPropertyName("integrations")]
        public List<Integration> Integrations { get; set; } = [];
    }
}
