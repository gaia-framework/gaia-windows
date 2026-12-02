using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Dto.Auth;

public sealed class AuthorizationSessionDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("clientId")]
    public string ClientId { get; set; } = string.Empty;

    [JsonPropertyName("clientLabel")]
    public string ClientLabel { get; set; } = string.Empty;

    [JsonPropertyName("lastUsedAt")]
    public DateTimeOffset LastUsedAt { get; set; }

    [JsonPropertyName("expiresAt")]
    public DateTimeOffset ExpiresAt { get; set; }

    [JsonPropertyName("current")]
    public bool Current { get; set; }

    [JsonPropertyName("authenticationProvider")]
    public string? AuthenticationProvider { get; set; }

    public string DisplayName => Current ? $"{ClientLabel} (current)" : ClientLabel;
    public string ActivityLabel => $"Last active {LastUsedAt.LocalDateTime:g} · Expires {ExpiresAt.LocalDateTime:g}";
    public string AuthenticationLabel => AuthenticationProvider?.ToLowerInvariant() switch
    {
        "msentra" => "Authenticated with Microsoft",
        "google" => "Authenticated with Google",
        "apple" => "Authenticated with Apple",
        "passkey" => "Authenticated with passkey",
        "email" => "Authenticated with email",
        _ => "Authentication method unavailable",
    };
    public bool CanRevoke => !Current;
}

public sealed class AuthorizationSessionsResponseDto
{
    [JsonPropertyName("sessions")]
    public List<AuthorizationSessionDto> Sessions { get; set; } = [];
}

public sealed class AuthorizationSessionsRevokedDto
{
    [JsonPropertyName("revoked")]
    public int Revoked { get; set; }
}
