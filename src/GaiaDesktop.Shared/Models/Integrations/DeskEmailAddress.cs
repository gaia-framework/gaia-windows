using System.Text.RegularExpressions;

namespace GaiaDesktop.Shared.Models.Integrations;

internal static class DeskEmailAddress
{
    // Desk and mail tracking both require the Framework's z.email().max(254) format.
    // MailAddress also accepts local domains and display names that the server rejects.
    private static readonly Regex Address = new(
        @"\A(?:[A-Za-z0-9_'+-]+\.)*[A-Za-z0-9_'+-]*[A-Za-z0-9_+-]@" +
        @"(?:[A-Za-z0-9][A-Za-z0-9-]*\.)+[A-Za-z]{2,}\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static bool IsValid(string? value) => value is { Length: > 0 and <= 254 } && Address.IsMatch(value);
}
