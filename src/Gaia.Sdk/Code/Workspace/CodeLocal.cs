using System.Text.Json;

namespace Gaia.Sdk.Code;

public sealed record CodeRepositoryStatus(string Base, int Changed, string[] Paths, bool Check);

public sealed record CodeLocation(string Directory);

public sealed partial class CodeConnection
{
    public Task<bool> IsWorktreeCurrentAsync(CodeSession session, CancellationToken token = default)
        => Sessions.IsWorktreeCurrentAsync(session, token);

    public Task<CodeRepositoryStatus> RepositoryStatusAsync(string targetId,
        CancellationToken cancellationToken = default)
        => RepositoryStatusForBranchAsync(targetId, null, cancellationToken);

    /// <summary>Preview the actual starting commit for a local checkout before confirming a new worktree.</summary>
    public async Task<CodeRepositoryStatus> RepositoryStatusForBranchAsync(string targetId, string? baseBranch,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        var path = "/code/repositories/status?target=" + Uri.EscapeDataString(targetId);
        if (baseBranch != null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(baseBranch);
            path += "&baseBranch=" + Uri.EscapeDataString(baseBranch);
        }

        var status = await Sessions.ReadWorkspaceAsync<CodeRepositoryStatus>(HttpMethod.Get, path, null, cancellationToken);
        if (!ValidBase(status.Base) || status.Changed < 0 || status.Paths == null ||
            status.Paths.Length > status.Changed || status.Paths.Any(path => !Relative(path) || path.Any(char.IsControl)))
            throw new JsonException("Unexpected repository status.");
        return status;
    }

    public async Task<CodeLocation> WorktreeLocationAsync(string id, CancellationToken cancellationToken = default)
    {
        var location = await Sessions.ReadWorkspaceAsync<CodeLocation>(HttpMethod.Get,
            CodeSessionsClient.Path(id) + "/location", null, cancellationToken);
        if (string.IsNullOrWhiteSpace(location.Directory) || location.Directory.Any(char.IsControl))
            throw new JsonException("Unexpected worktree path.");
        return location;
    }

    public Task<CodeSession> CreateLocalAsync(Guid requestId, string targetId, string prompt,
        string? model, string expectedBase, CancellationToken cancellationToken = default)
        => CreateLocalTurnAsync(requestId, targetId, prompt, model, expectedBase, false, cancellationToken);

    public Task<CodeSession> CreateLocalTurnAsync(Guid requestId, string targetId, string prompt,
        string? model, string expectedBase, bool allowDebug, CancellationToken cancellationToken = default)
        => CreateLocalTurnAsync(requestId, targetId, prompt, expectedBase,
            new CodeTurnOptions(model, AllowDebug: allowDebug), cancellationToken: cancellationToken);

    public Task<CodeSession> CreateLocalTurnAsync(Guid requestId, string targetId, string prompt,
        string expectedBase, CodeTurnOptions options, CodeAgentOptions? agents = null,
        CancellationToken cancellationToken = default)
    {
        if (!ValidBase(expectedBase)) throw new ArgumentException("Expected a full Git commit ID.", nameof(expectedBase));

        var body = CodeSessionsClient.CreateTurnBody(requestId, targetId, prompt, options, agents);
        body["expectedBase"] = expectedBase;
        return Sessions.ReadSessionAsync(HttpMethod.Post, "/code/sessions", body, null, cancellationToken);
    }

    internal static bool ValidBase(string? value) => value is { Length: 40 or 64 } && value.All(char.IsAsciiHexDigitLower);
}
