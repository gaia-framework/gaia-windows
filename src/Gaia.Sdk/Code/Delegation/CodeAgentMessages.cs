using System.Text.Json;

namespace Gaia.Sdk.Code;

public sealed record CodeAgentChange(string Path, long Additions, long Deletions);

public sealed record CodeAgentMessage(string Id, string Role, string Text, DateTimeOffset At);

/// <summary>A chronological page of public messages. Before is the opaque cursor for the preceding page.</summary>
public sealed record CodeAgentPage(CodeAgentMessage[] Messages, string? Before = null);

public sealed partial class CodeSessionsClient
{
    public async Task<CodeAgentPage> GetAgentMessagesAsync(string sessionId, string activityId, string agentId,
        string? before = null, CancellationToken cancellationToken = default)
    {
        if (!ValidId(agentId) || agentId.Any(char.IsControl))
            throw new ArgumentException("Expected a single agent identifier.", nameof(agentId));

        ArgumentException.ThrowIfNullOrWhiteSpace(activityId);
        if (before != null) ArgumentException.ThrowIfNullOrWhiteSpace(before);

        var route = $"{Path(sessionId)}/agents/{Uri.EscapeDataString(agentId)}?activity={Uri.EscapeDataString(activityId)}";
        if (before != null) route += "&before=" + Uri.EscapeDataString(before);

        var page = await SendScopedAsync<CodeAgentPage>(HttpMethod.Get, route, null, cancellationToken);
        if (page.Messages == null || page.Messages.Any(item =>
            item == null || string.IsNullOrWhiteSpace(item.Id) || item.At == default || item.Text == null ||
            item.Role is not ("lead" or "assistant" or "tool" or "status")) ||
            page.Before != null && (page.Before == before || string.IsNullOrWhiteSpace(page.Before)))
            throw new JsonException("Unexpected agent transcript response.");

        return page;
    }
}
