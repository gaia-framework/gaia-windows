using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Code;

public sealed record CodeProject(string Id, string Name, bool Pinned);

public sealed record CodeAssignment(string SessionId, bool Pinned, string? ProjectId, long? ArchivedVersion = null);

public sealed record CodeLinkedCheck(string SessionId, long Version, string Revision, Guid RequestId);

public sealed record CodeProjects(CodeProject[] Projects, CodeAssignment[] Items, long Version)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeLinkedCheck[]? LinkedChecks { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeLinkedCheck[]? CheckBatch { get; init; }

    private static bool InvalidReceipts(CodeLinkedCheck[] entries) =>
        entries.Any(item => item == null || string.IsNullOrWhiteSpace(item.SessionId) ||
            item.Version <= 0 || string.IsNullOrWhiteSpace(item.Revision) || item.RequestId == Guid.Empty) ||
        entries.DistinctBy(item => item.SessionId).Count() != entries.Length ||
        entries.DistinctBy(item => item.RequestId).Count() != entries.Length;

    internal static CodeProjects Validate(CodeProjects result)
    {
        if (result.LinkedChecks is { } pair && (pair.Length != 2 || InvalidReceipts(pair)))
            throw new JsonException("Invalid linked checks.");

        if (result.CheckBatch is { } group && (group.Length is < 2 or > 8 || InvalidReceipts(group)))
            throw new JsonException("Invalid saved check group.");

        if (result.Projects == null || result.Items == null || result.Version < 0 ||
            result.Projects.Any(item => item == null || string.IsNullOrWhiteSpace(item.Id)) ||
            result.Projects.DistinctBy(item => item.Id).Count() != result.Projects.Length ||
            result.Items.DistinctBy(item => item?.SessionId).Count() != result.Items.Length ||
            result.Items.Any(item => item == null || string.IsNullOrWhiteSpace(item.SessionId)))
            throw new JsonException("Invalid Code projects response.");

        return result;
    }
}

public sealed record CodeQuestion(string Question, string Answer);

public sealed record CodeDiscussion(CodeQuestion[] Messages);

public sealed partial class CodeConnection
{
    private sealed record Assignment(long Version, string SessionId, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? ProjectId)
    {
        public string Action { get; } = "assign";
    }

    private const string ProjectsRoute = "/code/projects";

    public Task<CodeReview> DiffAsync(string id, string scope, CancellationToken token = default)
    {
        if (scope is not ("branch" or "last" or "uncommitted" or "unstaged" or "staged" or "committed"))
            throw new ArgumentException("Unknown review scope.", nameof(scope));

        return Sessions.ReadWorkspaceAsync<CodeReview>(HttpMethod.Get,
            CodeSessionsClient.Path(id) + "/diff?scope=" + scope, null, token);
    }

    public Task<CodeProjects> ProjectsAsync(CancellationToken token = default) => ProjectsAsync(null, token);

    public Task<CodeProjects> CreateProjectAsync(long version, string name, CancellationToken token = default)
        => ProjectsAsync(new { version, action = "create", name }, token);

    public Task<CodeProjects> RenameProjectAsync(long version, string projectId, string name, CancellationToken token = default)
        => ProjectsAsync(new { version, action = "rename", projectId, name }, token);

    public Task<CodeProjects> RemoveProjectAsync(long version, string projectId, CancellationToken token = default)
        => ProjectsAsync(new { version, action = "remove", projectId }, token);

    public Task<CodeProjects> PinProjectAsync(long version, string projectId, bool pinned, CancellationToken token = default)
        => ProjectsAsync(new { version, action = "pinProject", projectId, pinned }, token);

    public Task<CodeProjects> PinSessionAsync(long version, string sessionId, bool pinned, CancellationToken token = default)
        => ProjectsAsync(new { version, action = "pin", sessionId, pinned }, token);

    public Task<CodeProjects> AssignSessionAsync(long version, string sessionId, string? projectId, CancellationToken token = default)
        => ProjectsAsync(new Assignment(version, sessionId, projectId), token);

    public Task<CodeProjects> ArchiveSessionAsync(long version, CodeSession session, bool archived, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentOutOfRangeException.ThrowIfNegative(version);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(session.Version);
        if (session.InProgress)
            throw new InvalidOperationException("Wait for the active task to finish before archiving.");
        return ProjectsAsync(new { version, action = "archive", sessionId = session.Id, sessionVersion = session.Version, archived }, token);
    }

    private async Task<CodeProjects> ProjectsAsync(object? action, CancellationToken token)
    {
        var result = await Sessions.ReadWorkspaceAsync<CodeProjects>(action == null ? HttpMethod.Get : HttpMethod.Post,
            ProjectsRoute, action, token);
        return CodeProjects.Validate(result);
    }

    public Task<CodeDiscussion> SideDiscussionAsync(string id, CancellationToken token = default)
        => Sessions.ReadWorkspaceAsync<CodeDiscussion>(HttpMethod.Get, CodeSessionsClient.Path(id) + "/side", null, token);

    public Task<CodeDiscussion> AskAsync(string id, Guid requestId, string question, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        return Sessions.ReadWorkspaceAsync<CodeDiscussion>(HttpMethod.Post, CodeSessionsClient.Path(id) + "/side",
            new { question, requestId }, token);
    }
}
