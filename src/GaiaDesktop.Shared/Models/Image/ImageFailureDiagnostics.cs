using System.Globalization;

namespace GaiaDesktop.Shared.Models.Image;

/// <summary>Allowlisted diagnostics: never serialize exception messages, inner exceptions or request data.</summary>
public static class ImageFailureDiagnostics
{
    public static string Describe(Exception error, int? statusCode = null)
    {
        statusCode ??= error is HttpRequestException { StatusCode: { } status } ? (int)status : null;
        return $"Type={error.GetType().Name}; HResult=0x{error.HResult:X8}; HttpStatus={statusCode?.ToString(CultureInfo.InvariantCulture) ?? "unavailable"}";
    }
}
