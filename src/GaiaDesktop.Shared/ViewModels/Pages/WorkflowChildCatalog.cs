using Gaia.Sdk.Workflows;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public sealed class WorkflowChildCatalog(WorkflowsClient client, string? parentId, string? projectId)
{
    public bool IsCandidate(Workflow workflow) => workflow.Id != parentId && workflow.Status == "active"
        && workflow.PublishedVersion.HasValue && workflow.ProjectId == projectId;

    public async Task<WorkflowPage> FindAsync(string search, string? cursor, CancellationToken token)
    {
        var seen = new HashSet<string?>();
        while (seen.Add(cursor))
        {
            var page = await client.ListPageAsync(search, cursor, WorkflowCatalogFilter.Active, token);
            var eligible = page.Workflows.Where(IsCandidate).ToArray();
            if (eligible.Length > 0 || page.NextCursor is null) return new(eligible, page.NextCursor);
            cursor = page.NextCursor;
        }
        throw new InvalidOperationException("The workflow catalog returned a repeated cursor.");
    }

    public Task<Workflow> GetAsync(string id, CancellationToken token) => client.GetAsync(id, token);

    public async Task<int[]> VersionsAsync(string id, CancellationToken token) =>
        (await client.VersionsAsync(id, token)).Select(version => version.Version).Distinct().OrderDescending().ToArray();
}
