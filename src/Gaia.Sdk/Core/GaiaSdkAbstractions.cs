using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Core;

public interface IGaiaEndpointProvider
{
    string ApiBaseUrl { get; }
    string? ConfirmedIssuer => null;
}

public interface IGaiaTokenProvider
{
    string? GetAccessToken();
}

/// <summary>Optional notifications for in-memory credential renewal and immediate sign-out fencing.</summary>
public interface IGaiaAuthorizationNotifications
{
    long AuthorizationGeneration { get; }

    event Action? AuthorizationChanged;
}

public interface IGaiaAuthRefreshHandler
{
    Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default);
}

public static class GaiaJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };
}
