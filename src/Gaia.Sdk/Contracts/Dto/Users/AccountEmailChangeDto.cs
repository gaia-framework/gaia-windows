using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Dto.Users;

public sealed class AccountEmailChangeStatusDto
{
    [JsonPropertyName("availability")]
    public string Availability { get; set; } = "available";

    [JsonPropertyName("status")]
    public string Status { get; set; } = "none";

    [JsonPropertyName("email")]
    public string? Email { get; set; }

    [JsonPropertyName("expiresAt")]
    public DateTimeOffset? ExpiresAt { get; set; }

    [JsonPropertyName("resendAvailableAt")]
    public DateTimeOffset? ResendAvailableAt { get; set; }

    [JsonPropertyName("eligibleEmails")]
    public IReadOnlyList<AccountEmailChangeEligibleEmailDto> EligibleEmails { get; set; } = [];

    public bool IsPending => string.Equals(Status, "pending", StringComparison.OrdinalIgnoreCase);

    public bool IsAvailable => string.Equals(Availability, "available", StringComparison.OrdinalIgnoreCase);
}

public sealed class AccountEmailChangeEligibleEmailDto
{
    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("providers")]
    public IReadOnlyList<string> Providers { get; set; } = [];

    public string DisplayLabel => Providers.Count == 0
        ? Email
        : $"{Email} ({string.Join(", ", Providers.Select(FormatProvider))})";

    private static string FormatProvider(string provider) => provider switch
    {
        "msentra" => "Microsoft",
        "email" => "Email",
        "google" => "Google",
        "apple" => "Apple",
        _ => provider,
    };
}

public sealed record RequestAccountEmailChangeDto(
    [property: JsonPropertyName("newEmail")] string NewEmail);
