using System.Globalization;
using System.Security.Cryptography;
using Gaia.Sdk.Integrations.Desk;

namespace GaiaDesktop.Shared.ViewModels.Desk;

/// <summary>Read only the server's file evidence slot. Other details can contain provider text.</summary>
internal sealed record DeskDocumentEvidence(string Name, int Bytes, string Hash)
{
    private const string Separator = " · ";
    private const string HashMarker = " bytes · SHA-256 ";

    internal static DeskDocumentEvidence? Read(DeskItem item)
    {
        if (item.Input.Kind != "document" && item.Input.AttachmentId == null)
            return null;

        var index = item.Input.Provider == "local" ? 1 : 0;
        if (item.Input.RecipientSources is { Length: > 0 })
            index++;

        var line = item.Details?.ElementAtOrDefault(index);
        if (string.IsNullOrEmpty(line))
            return null;

        var marker = line.LastIndexOf(HashMarker, StringComparison.Ordinal);
        if (marker <= 0 || line.Length != marker + HashMarker.Length + 64)
            return null;

        var nameEnd = line.LastIndexOf(Separator, marker - 1, StringComparison.Ordinal);
        if (nameEnd <= 0)
            return null;

        var digits = line.AsSpan(nameEnd + Separator.Length, marker - nameEnd - Separator.Length);
        if (digits.Length is < 1 or > 7 || digits[0] == '0'
            || !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var bytes)
            || bytes > DeskClient.MaximumDocumentBytes)
            return null;

        var hash = line[(marker + HashMarker.Length)..];
        return hash.All(char.IsAsciiHexDigitLower) ? new(line[..nameEnd], bytes, hash) : null;
    }

    internal bool Matches(byte[] data) => data.Length == Bytes && Convert.ToHexStringLower(SHA256.HashData(data)) == Hash;
}
