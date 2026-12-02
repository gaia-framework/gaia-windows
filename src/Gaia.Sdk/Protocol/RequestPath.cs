namespace Gaia.Sdk.Protocol;

internal static class RequestPath
{
    internal static string Segment(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value is "." or "..")
            throw new ArgumentException("A resource identifier cannot be a dot path segment.", nameof(value));
        return Uri.EscapeDataString(value);
    }
}
