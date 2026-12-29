using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Dto.Conversations;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;

namespace Gaia.Sdk.Projects;

public sealed record GaiaProject(string Id, string Name, string? Instructions, string MemoryMode, int Revision, bool Pinned, string? DefaultAssistantId);
public sealed record ProjectEntry(string Id, string Title, string? Status = null, bool OriginalAvailable = false)
{
    public string? ProjectId { get; init; }
    public string? ErrorCode { get; init; }
    public string? Provider { get; init; }
}

public sealed class ProjectsClient(HttpClient http, IGaiaEndpointProvider endpoint, IGaiaTokenProvider tokens, IGaiaAuthRefreshHandler refresh)
    : GaiaApiClient(http, endpoint, tokens, refresh)
{
    private const string ProjectIdKey = "projectId";

    private sealed record Chats(List<ConversationDto> Conversations);
    private sealed record Memory(string Id, string Content);
    private sealed record MemoryPage(List<Memory> Memories, string? NextCursor);
    private sealed record Document(string Id, string? SourceName, string Status, bool OriginalAvailable, string? ErrorCode, string? Provider, string? ProjectId);
    private sealed record Documents(List<Document> Items, bool HasMore);

    public Task<List<GaiaProject>> ListAsync(CancellationToken ct) => GetJsonAsync<List<GaiaProject>>("/projects", ct);

    public Task<GaiaProject> SaveAsync(GaiaProject? project, string name, string instructions, string mode, string? assistant, CancellationToken ct)
    {
        var body = new JsonObject { ["name"] = name.Trim(), ["instructions"] = instructions };
        if (project is null)
        {
            body["memoryMode"] = mode;
            if (assistant is not null) body["defaultAssistantId"] = assistant;
            return SendJsonAsync<GaiaProject>(HttpMethod.Post, "/projects", body, ct);
        }

        body["expectedRevision"] = project.Revision;
        body["defaultAssistantId"] = assistant;
        if (mode != project.MemoryMode)
        {
            if (mode != "project-only" || project.MemoryMode != "default")
                throw new ArgumentException("An existing project can only change from default to project-only.", nameof(mode));

            body["memoryMode"] = mode;
        }
        return SendJsonAsync<GaiaProject>(HttpMethod.Patch, ProjectPath(project), body, ct);
    }

    public Task<GaiaProject> PinAsync(GaiaProject project, CancellationToken ct) =>
        SendJsonAsync<GaiaProject>(HttpMethod.Patch, ProjectPath(project), new { expectedRevision = project.Revision, pinned = !project.Pinned }, ct);

    public Task DeleteAsync(GaiaProject project, CancellationToken ct) =>
        SendForSuccessAsync(HttpMethod.Delete, ProjectPath(project), cancellationToken: ct);

    public async Task<List<ConversationDto>> ChatsAsync(CancellationToken ct) =>
        (await GetJsonAsync<Chats>("/conversations", ct)).Conversations;

    public Task<ConversationDto> CreateChatAsync(GaiaProject project, string model, bool inheritAssistant, string? assistantId, CancellationToken ct)
    {
        var body = new JsonObject { [ProjectIdKey] = project.Id, ["title"] = "New chat", ["model"] = model };
        if (!inheritAssistant) body["assistantId"] = assistantId;
        return SendJsonAsync<ConversationDto>(HttpMethod.Post, "/conversations", body, ct);
    }

    public Task MoveAsync(string id, GaiaProject? destination, CancellationToken ct) =>
        SendForSuccessAsync(HttpMethod.Put, $"/projects/conversations/{Uri.EscapeDataString(id)}", new JsonObject { [ProjectIdKey] = destination?.Id }, ct);

    public Task AddMemoryAsync(GaiaProject project, string text, CancellationToken ct) =>
        SendForSuccessAsync(HttpMethod.Post, "/memories", new { projectId = project.Id, memory = text }, ct);

    public async Task<List<ProjectEntry>> MemoriesAsync(GaiaProject project, CancellationToken ct)
    {
        List<ProjectEntry> entries = [];
        var path = $"/memories?projectId={Uri.EscapeDataString(project.Id)}&limit=100";
        string? cursor = null;
        do
        {
            var page = await GetJsonAsync<MemoryPage>(cursor is null ? path : $"{path}&cursor={Uri.EscapeDataString(cursor)}", ct);
            entries.AddRange(page.Memories.Select(m => new ProjectEntry(m.Id, m.Content)));
            cursor = page.NextCursor;
        } while (!string.IsNullOrEmpty(cursor));
        return entries;
    }

    public async Task<List<ProjectEntry>> DocumentsAsync(GaiaProject? project, CancellationToken ct)
    {
        List<ProjectEntry> entries = [];
        while (true)
        {
            var scope = project is null ? "" : $"&projectId={Uri.EscapeDataString(project.Id)}";
            var page = await GetJsonAsync<Documents>($"/embeddings/documents?offset={entries.Count}{scope}", ct);
            entries.AddRange(page.Items.Select(d => new ProjectEntry(d.Id, d.SourceName ?? "Reference", d.Status, d.OriginalAvailable) { ProjectId = d.ProjectId, ErrorCode = d.ErrorCode, Provider = d.Provider }));
            if (!page.HasMore || page.Items.Count == 0) return entries;
        }
    }

    public async Task UploadAsync(GaiaProject? project, string name, byte[] bytes, CancellationToken ct)
    {
        if (bytes.Length > 20 * 1024 * 1024) throw new ArgumentException("Choose a document under 20 MiB.");
        var mime = Path.GetExtension(name).ToLowerInvariant() switch
        {
            ".pdf" => "application/pdf",
            ".md" => "text/markdown",
            ".txt" => "text/plain",
            _ => throw new ArgumentException("Choose a PDF, Markdown or text document.")
        };
        using var response = await SendAsync(token =>
        {
            var request = CreateJsonRequest(HttpMethod.Post, "/embeddings/documents", null, token);
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue(mime);
            var form = new MultipartFormDataContent { { file, "file", Path.GetFileName(name) } };
            if (project is not null) form.Add(new StringContent(project.Id), ProjectIdKey);
            request.Content = form;
            return request;
        }, ct);
    }

    private static string EntryPath(string id, bool document) =>
        (document ? "/embeddings/documents/" : "/memories/") + Uri.EscapeDataString(id);

    public Task MoveEntryAsync(string id, bool document, string? destination, CancellationToken ct) =>
        SendForSuccessAsync(HttpMethod.Put, EntryPath(id, document) + "/project", new JsonObject { [ProjectIdKey] = destination }, ct);

    public Task DeleteEntryAsync(string id, bool document, CancellationToken ct) =>
        SendForSuccessAsync(HttpMethod.Delete, EntryPath(id, document), cancellationToken: ct);

    public Task RetryAsync(string id, CancellationToken ct) =>
        SendForSuccessAsync(HttpMethod.Post, EntryPath(id, true) + "/retry", cancellationToken: ct);

    public async Task<byte[]> DownloadAsync(string id, CancellationToken ct)
    {
        using var response = await SendDownloadAsync(token => CreateJsonRequest(HttpMethod.Get, EntryPath(id, true) + "/content", null, token), ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    private static string ProjectPath(GaiaProject project) => $"/projects/{Uri.EscapeDataString(project.Id)}";
}
