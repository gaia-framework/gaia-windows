using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Models.Integrations;

public sealed class IntegrationCapability
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("description")] public string Description { get; set; } = string.Empty;
}

public sealed class GoogleIntegrationAccount
{
    [JsonPropertyName("provider")] public string Provider { get; set; } = "google";
    [JsonPropertyName("providerAccountId")] public string ProviderAccountId { get; set; } = string.Empty;
    [JsonPropertyName("providerAccountUsername")] public string ProviderAccountUsername { get; set; } = string.Empty;
    [JsonPropertyName("preferredCalendarId")]
    public string? PreferredCalendarId { get; set; }
    [JsonPropertyName("tenantId")]
    public string? TenantId { get; set; }
    [JsonPropertyName("accountKind")]
    public string? AccountKind { get; set; }
    [JsonPropertyName("email")]
    public string? Email { get; set; }
    [JsonPropertyName("displayName")]
    public string? DisplayName { get; set; }
    [JsonPropertyName("grantedCapabilities")] public string[] GrantedCapabilities { get; set; } = [];
    [JsonPropertyName("enabledCapabilities")] public string[] EnabledCapabilities { get; set; } = [];
    [JsonPropertyName("reconnectRequired")]
    public bool ReconnectRequired { get; set; }
    [JsonPropertyName("revocationPending")]
    public bool RevocationPending { get; set; }
    [JsonPropertyName("isDefaultFor")] public string[] IsDefaultFor { get; set; } = [];
}

public sealed class GoogleIntegrationAccountsResponse
{
    [JsonPropertyName("accounts")] public List<GoogleIntegrationAccount> Accounts { get; set; } = [];
    [JsonPropertyName("defaults")] public Dictionary<string, string> Defaults { get; set; } = [];
}

public sealed class GoogleIntegrationAccountResponse
{
    [JsonPropertyName("account")] public GoogleIntegrationAccount Account { get; set; } = new();
}

public sealed class GoogleIntegrationStartResponse
{
    [JsonPropertyName("txnId")] public string TransactionId { get; set; } = string.Empty;
    [JsonPropertyName("url")] public string Url { get; set; } = string.Empty;
}

public sealed class GoogleIntegrationTransaction
{
    [JsonPropertyName("txnId")] public string TransactionId { get; set; } = string.Empty;
    [JsonPropertyName("provider")] public string Provider { get; set; } = string.Empty;
    [JsonPropertyName("status")] public string Status { get; set; } = string.Empty;
    [JsonPropertyName("providerAccountId")]
    public string? ProviderAccountId { get; set; }
    [JsonPropertyName("error")]
    public string? Error { get; set; }
}
