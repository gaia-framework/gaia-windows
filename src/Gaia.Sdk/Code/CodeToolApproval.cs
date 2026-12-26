using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Code;

public sealed record CodeApprovalTool(string Name, string Summary, string? Detail = null);

public sealed record CodeToolApproval(string Id, string Summary, DateTimeOffset CreatedAt, CodeApprovalTool[] Tools)
{
    [JsonIgnore]
    public bool Complete => !string.IsNullOrWhiteSpace(Id) && !string.IsNullOrWhiteSpace(Summary) &&
        CreatedAt != default && Tools is { Length: > 0 } && Tools.All(tool =>
            tool != null && !string.IsNullOrWhiteSpace(tool.Name) && !string.IsNullOrWhiteSpace(tool.Summary));
}

public sealed partial class CodeSessionsClient
{
    /// <summary>Resolve only the displayed request. Reconcile a missing response by reading the session.</summary>
    public async Task<CodeSession> DecideToolApprovalAsync(CodeSession session, bool approve,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session is not { State: "running", Approval: { Complete: true } request })
            throw new ArgumentException("Review the complete pending tool request first.", nameof(session));

        var body = new { approvalId = request.Id, decision = approve ? "approve" : "reject" };
        var updated = await SendScopedAsync<CodeSession>(HttpMethod.Post, Path(session.Id) + "/approval",
            body, cancellationToken, allowRefresh: false);
        if (updated.Id != session.Id || updated.Version < session.Version || updated.Approval?.Id == request.Id)
            throw new JsonException("Refresh to confirm the tool decision.");

        return updated;
    }
}
