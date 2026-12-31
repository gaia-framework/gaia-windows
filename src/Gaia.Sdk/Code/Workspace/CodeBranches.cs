using System.Text.Json;

namespace Gaia.Sdk.Code;

/// <summary>Available starting points for one repository, distinct from the new task branch.</summary>
public sealed record CodeBranches(string DefaultBranch, string[] Branches, bool Truncated);

public sealed partial class CodeSessionsClient
{
    public async Task<CodeBranches> BranchesAsync(string targetId, CancellationToken cancellationToken = default)
    {
        if (!ValidId(targetId))
            throw new ArgumentException("Expected a single repository identifier.", nameof(targetId));

        var path = "/code/targets/" + Uri.EscapeDataString(targetId) + "/branches";
        var result = await SendScopedAsync<CodeBranches>(HttpMethod.Get, path, null, cancellationToken);
        if (string.IsNullOrWhiteSpace(result.DefaultBranch) || result.DefaultBranch.Any(char.IsControl) ||
            result.Branches == null || result.Branches.Any(name => string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl)))
            throw new JsonException("Invalid starting branch list.");

        return result;
    }
}
