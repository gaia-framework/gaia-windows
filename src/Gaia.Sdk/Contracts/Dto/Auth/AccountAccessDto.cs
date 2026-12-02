using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Dto.Auth;

public sealed class AuthCapabilitiesDto
{
    public AuthMethodCapabilitiesDto Methods { get; set; } = new();
}

public sealed class AuthMethodCapabilitiesDto
{
    public MicrosoftAuthCapabilityDto Microsoft { get; set; } = new();
}

public sealed class MicrosoftAuthCapabilityDto
{
    public bool Enabled { get; set; }
    public string Authority { get; set; } = string.Empty;
    public bool OrganizationalAccounts { get; set; }
    public bool PersonalAccounts { get; set; }
}

public sealed class IdentityLinkStartDto
{
    [JsonPropertyName("flow")]
    public string Flow { get; set; } = string.Empty;
    [JsonPropertyName("provider")]
    public string Provider { get; set; } = string.Empty;
    [JsonPropertyName("linkToken")]
    public string? LinkToken { get; set; }
    [JsonPropertyName("authorizationUrl")]
    public string? AuthorizationUrl { get; set; }
    [JsonPropertyName("expiresAt")]
    public DateTimeOffset ExpiresAt { get; set; }
}

public sealed class HostedPasskeyAccountAccessStartDto
{
    public string Action { get; set; } = string.Empty;
    public string ActionToken { get; set; } = string.Empty;
    public string AuthorizationUrl { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
}

public sealed class TotpStatusDto
{
    public bool Enabled { get; set; }
    public bool Enrolled { get; set; }
    public string? AuthenticatorId { get; set; }
    public bool BackupCodesEnabled { get; set; }
    public int BackupCodesRemaining { get; set; }
}

public sealed class StartTotpEnrollmentDto
{
    public string ChallengeToken { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
    public string Secret { get; set; } = string.Empty;
    public string Issuer { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public string OtpauthUri { get; set; } = string.Empty;
    public string Algorithm { get; set; } = string.Empty;
    public int Digits { get; set; }
    public int PeriodSeconds { get; set; }
}

public sealed class CompleteTotpEnrollmentDto
{
    public string AuthenticatorId { get; set; } = string.Empty;
    public IReadOnlyList<string> RecoveryCodes { get; set; } = [];
}

public sealed class RegenerateTotpRecoveryCodesDto
{
    public IReadOnlyList<string> RecoveryCodes { get; set; } = [];
}
