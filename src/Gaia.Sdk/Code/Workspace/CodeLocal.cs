using System.Text.Json;

namespace Gaia.Sdk.Code;

public sealed record CodeRepositoryStatus(string Base, int Changed, string[] Paths, bool Check);

public sealed record CodeLocation(string Directory);

public sealed partial class CodeConnection
{
    public Task<bool> IsWorktreeCurrentAsync(CodeSession session, CancellationToken token = default)
        => Sessions.IsWorktreeCurrentAsync(session, token);

    public async Task<CodeRepositoryStatus> RepositoryStatusAsync(string targetId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        var status = await Sessions.ReadWorkspaceAsync<CodeRepositoryStatus>(HttpMethod.Get,
            "/code/repositories/status?target=" + Uri.EscapeDataString(targetId), null, cancellationToken);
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
        => CreateLocalTurnAsync(requestId, targetId, prompt, model, expectedBase, default, allowDebug, cancellationToken);

    public Task<CodeSession> CreateLocalTurnAsync(Guid requestId, string targetId, string prompt,
        string? model, string expectedBase, CodeReasoning reasoning, bool allowDebug,
        CancellationToken cancellationToken = default)
        => CreateLocalTurnAsync(requestId, targetId, prompt, model, expectedBase, reasoning, allowDebug, null, cancellationToken);

    public Task<CodeSession> CreateLocalTurnAsync(Guid requestId, string targetId, string prompt,
        string? model, string expectedBase, CodeReasoning reasoning, bool allowDebug,
        CodePermissions? permissions, CancellationToken cancellationToken)
        => CreateLocalTurnAsync(requestId, targetId, prompt, model, expectedBase, reasoning, allowDebug, permissions,
            [], null, cancellationToken);

    public Task<CodeSession> CreateLocalTurnAsync(Guid requestId, string targetId, string prompt,
        string? model, string expectedBase, CodeReasoning reasoning, bool allowDebug,
        CodePermissions? permissions, IReadOnlyList<Guid> attachmentIds, string? delegation, CancellationToken cancellationToken)
        => CreateLocalTurnAsync(requestId, targetId, prompt, model, expectedBase, reasoning, allowDebug, permissions,
            attachmentIds, delegation, null, cancellationToken);

    public Task<CodeSession> CreateLocalTurnAsync(Guid requestId, string targetId, string prompt,
        string? model, string expectedBase, CodeReasoning reasoning, bool allowDebug,
        CodePermissions? permissions, IReadOnlyList<Guid> attachmentIds, string? delegation,
        string? agentWorkspace, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        if (model != null) ArgumentException.ThrowIfNullOrWhiteSpace(model);
        if (!ValidBase(expectedBase)) throw new ArgumentException("Expected a full Git commit ID.", nameof(expectedBase));

        var body = CodeSessionsClient.CreateTurnBody(requestId, targetId, prompt, model, reasoning, allowDebug,
            permissions, delegation, agentWorkspace);
        body["expectedBase"] = expectedBase;
        CodeSessionsClient.ApplyAttachments(body, attachmentIds);
        return Sessions.ReadSessionAsync(HttpMethod.Post, "/code/sessions", body, null, cancellationToken);
    }

    private static bool ValidBase(string? value) => value is { Length: 40 or 64 } && value.All(char.IsAsciiHexDigitLower);
}
