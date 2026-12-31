using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    private static CodeCapabilities ImportAccess => new(true, 1, true, true, []) { ManagedRepositories = true };

    private const string CatalogBody = """
        {"connected":true,"limit":4,"page":2,"hasMore":true,
         "available":[{"repository":"team/docs","repositoryId":"321","branch":"main","private":true}],
         "imported":[{"repository":"team/week","repositoryId":"432","branch":"dev","private":false,
            "targetId":"managed-123","revision":"0123456789012345678901234567890123456789","updatedAt":"2026-12-01T00:00:00Z"}]}
        """;

    [Fact]
    public async Task CatalogUsesScopedSearchAndIdentityBoundChanges()
    {
        using var peer = new Peer(HttpStatusCode.OK, CatalogBody);
        for (int i = 0; i < 3; i++) peer.More.Enqueue("""{"ok":true}""");
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);
        var listed = await client.GitHubRepositoriesAsync(ImportAccess, "team/docs&?", 2);
        Assert.True(listed.Connected && listed.HasMore && listed.Available[0].Private);
        await client.ImportRepositoryAsync(ImportAccess, listed.Available.Single());
        var source = listed.Imported.Single();
        await client.RefreshRepositoryAsync(ImportAccess, source);
        await client.RemoveRepositoryAsync(ImportAccess, source);
        Assert.Equal("/api/v1/code/github/repositories?page=2&q=team%2Fdocs%26%3F", peer.Requests[0].Path);
        Assert.Equal(4, peer.Requests.Count);
        for (int i = 1; i <= 3; i++)
        {
            Assert.Equal("/api/v1/code/github/repositories", peer.Requests[i].Path);
            using var json = JsonDocument.Parse(peer.Requests[i].Body);
            var body = json.RootElement;
            Assert.Equal(3, body.EnumerateObject().Count());
            Assert.Equal(i switch { 1 => "import", 2 => "refresh", _ => "remove" }, body.GetProperty("action").GetString());
            Assert.Equal(i == 1 ? "321" : source.TargetId, body.GetProperty(i == 1 ? "repositoryId" : "targetId").GetString());
            Assert.Equal(i == 1 ? "team/docs" : source.Revision, body.GetProperty(i == 1 ? "repository" : "revision").GetString());
        }
    }

    [Fact]
    public async Task RejectsUnapprovedOrMalformedCatalogRequests()
    {
        using var peer = new Peer(HttpStatusCode.OK, CatalogBody);
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.GitHubRepositoriesAsync(ImportAccess with { ManagedRepositories = false }));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.GitHubRepositoriesAsync(ImportAccess with { CanCreate = false }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.GitHubRepositoriesAsync(ImportAccess, page: 1001));
        await Assert.ThrowsAsync<ArgumentException>(() => client.GitHubRepositoriesAsync(ImportAccess, new string('x', 101)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.ImportRepositoryAsync(ImportAccess, new("https://example.org", "32", "main", true)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.RemoveRepositoryAsync(ImportAccess, new("team/docs", "32", "main", true, "docs", "stale", default)));
        Assert.Empty(peer.Requests);
        await Assert.ThrowsAsync<JsonException>(() => client.GitHubRepositoriesAsync(ImportAccess, page: 1));
        await Assert.ThrowsAsync<JsonException>(() => client.ImportRepositoryAsync(ImportAccess, new("team/docs", "32", "main", true)));
    }
}
