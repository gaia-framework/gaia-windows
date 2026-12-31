using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Code;

/// <summary>Explicit grants for a single paired Code session. Both flags are required, including on reset.</summary>
public sealed record CodePermissions(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] bool Debug,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] bool AutoApprove)
{
    public static CodePermissions Ask { get; } = new(false, false);

    internal static void Apply(Dictionary<string, object?> body, bool allowDebug, CodePermissions? permissions)
    {
        if (allowDebug && permissions?.Debug == true)
            throw new ArgumentException("Choose one debugger scope.", nameof(permissions));

        if (allowDebug) body["allowDebug"] = true;
        if (permissions != null) body["permissions"] = permissions;
    }
}

public sealed partial class CodeSessionsClient
{
    /// <summary>Revoke both grants without changing the outcome of a pending approval.</summary>
    public async Task<CodeSession> RevokePermissionsAsync(CodeSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(session.Version);
        var body = new { permissions = CodePermissions.Ask, version = session.Version };
        var updated = await SendScopedAsync<CodeSession>(HttpMethod.Post, Path(session.Id) + "/permissions",
            body, cancellationToken, allowRefresh: false);
        if (updated.Id != session.Id || updated.Version < session.Version ||
            updated.Permissions is { Debug: true } or { AutoApprove: true })
            throw new JsonException("Refresh to confirm permissions were revoked.");

        return updated;
    }
}
