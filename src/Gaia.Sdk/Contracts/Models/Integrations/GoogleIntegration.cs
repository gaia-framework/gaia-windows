using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Models.Integrations;

public sealed class IntegrationCapability
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("description")] public string Description { get; set; } = string.Empty;
}

public sealed record DeskPermissions(
    [property: JsonPropertyName("granted")] string[] Granted,
    [property: JsonPropertyName("enabled")] string[] Enabled,
    [property: JsonPropertyName("missing")] string[] Missing,
    [property: JsonPropertyName("isDefaultFor")] string[] IsDefaultFor);

public sealed class GoogleIntegrationAccount : IJsonOnDeserialized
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
    [JsonPropertyName("missingCapabilities")] public string[] MissingCapabilities { get; set; } = [];
    [JsonPropertyName("deskPermissions")] public DeskPermissions? DeskPermissions { get; set; }

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (DeskPermissions is not { } extra)
            return;

        GrantedCapabilities = GrantedCapabilities.Union(extra.Granted ?? []).ToArray();
        EnabledCapabilities = EnabledCapabilities.Union(extra.Enabled ?? []).ToArray();
        MissingCapabilities = MissingCapabilities.Union(extra.Missing ?? []).ToArray();
        IsDefaultFor = IsDefaultFor.Union(extra.IsDefaultFor ?? []).ToArray();
    }
}

public sealed class GoogleIntegrationAccountsResponse : IJsonOnDeserialized
{
    [JsonPropertyName("accounts")] public List<GoogleIntegrationAccount> Accounts { get; set; } = [];
    [JsonPropertyName("defaults")] public Dictionary<string, string> Defaults { get; set; } = [];

    void IJsonOnDeserialized.OnDeserialized()
    {
        var contactDefaults = Accounts.Where(account => account.IsDefaultFor.Contains("contacts"))
            .Select(account => account.ProviderAccountId).Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct().Take(2).ToArray();

        if (contactDefaults.Length == 1)
            Defaults["contacts"] = contactDefaults[0];
    }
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
