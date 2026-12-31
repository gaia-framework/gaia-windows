namespace Gaia.Sdk.Code;

/// <summary>Public navigation links contain only an opaque session ID. The receiver authenticates independently.</summary>
public static class CodeSessionLinks
{
    private const string NativePrefix = "gaia-code://session/";

    public static bool ValidId(string? value) => value is { Length: > 0 and <= 128 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    public static Uri? Native(string id) => ValidId(id) ? new Uri(NativePrefix + id) : null;

    public static string? ParseNative(string? value)
    {
        if (value?.StartsWith(NativePrefix, StringComparison.OrdinalIgnoreCase) != true) return null;
        var id = value[NativePrefix.Length..];
        return ValidId(id) ? id : null;
    }

    public static Uri? Web(string? origin, string id)
    {
        if (!ValidId(id) || !Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length > 0 || uri.Host.Length == 0)
            return null;

        // Reject extra delimiters and normalized paths even if the URI parser would remove them.
        var root = uri.GetLeftPart(UriPartial.Authority);
        if (!string.Equals(origin, root, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(origin, root + "/", StringComparison.OrdinalIgnoreCase))
            return null;

        return new Uri(root + "/?session=" + id);
    }
}
