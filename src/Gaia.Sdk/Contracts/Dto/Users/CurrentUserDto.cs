using System.Globalization;

namespace Gaia.Sdk.Contracts.Dto.Users;

public sealed class CurrentUserDto
{
    public string Id { get; set; } = string.Empty;
    public string? Name { get; set; }
    public string? Email { get; set; }
    public string Role { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public IReadOnlyList<UserIdentityDto> Identities { get; set; } = [];
    public IReadOnlyList<UserAuthenticatorDto> Authenticators { get; set; } = [];
}

public sealed class UserIdentityDto
{
    public string Id { get; set; } = string.Empty;
    public string Provider { get; set; } = string.Empty;
    public string ProviderUserId { get; set; } = string.Empty;
    public string? ProviderUsername { get; set; }
    public string? ProviderDisplayName { get; set; }
    public string? Email { get; set; }
    public DateTimeOffset? VerifiedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string ProviderLabel => Provider.ToLowerInvariant() switch
    {
        "email" => "Email and password",
        "msentra" => "Microsoft",
        "apple" => "Apple",
        "google" => "Google",
        "discord" => "Discord",
        "slack" => "Slack",
        "telegram" => "Telegram",
        _ => Provider,
    };
    public string AccountLabel => ProviderDisplayName ?? ProviderUsername ?? Email ?? "Linked account";
    public string ReferenceLabel => Email ?? ProviderUsername ?? ProviderUserId;
    public string LinkedDateLabel => CreatedAt.ToLocalTime().ToString("MMM d, yyyy", CultureInfo.CurrentCulture);
}

public sealed class UserAuthenticatorDto
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string? Nickname { get; set; }
    public string? VendorName { get; set; }
    public string? AuthenticatorName { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
    public string DisplayLabel => Nickname ?? AuthenticatorName ?? VendorName ?? "Passkey";
}
