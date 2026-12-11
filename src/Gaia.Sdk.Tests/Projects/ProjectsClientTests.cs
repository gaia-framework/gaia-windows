using Gaia.Sdk.Core;
using Gaia.Sdk.Projects;
using System.Net;
using System.Text.Json.Nodes;

namespace Gaia.Sdk.Tests.Projects;

public sealed class ProjectsClientTests
{
    [Theory]
    [InlineData(true, null, false)]
    [InlineData(false, null, true)]
    [InlineData(false, "override", true)]
    public async Task ChatAssistantChoicePreservesOmissionAndExplicitNull(bool inherit, string? assistant, bool present)
    {
        using var handler = new CaptureHandler();
        using var http = new HttpClient(handler);
        var authority = new Authority();
        var client = new ProjectsClient(http, authority, authority, authority);
        var project = new GaiaProject("p", "Project", null, "default", 8, true, "project-default");
        await client.CreateChatAsync(project, "model", inherit, assistant, CancellationToken.None);

        Assert.Equal("/api/v1/conversations", handler.Path);
        Assert.Equal("p", handler.Body!["projectId"]!.GetValue<string>());
        Assert.Equal(present, handler.Body.ContainsKey("assistantId"));
        Assert.Equal(assistant, handler.Body["assistantId"]?.GetValue<string>());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "Sign in to GAIA again to download this file.")]
    [InlineData(HttpStatusCode.NotFound, "The file could not be downloaded.")]
    public async Task OriginalDownloadReportsSafeFileErrors(HttpStatusCode status, string message)
    {
        using var http = new HttpClient(new DownloadFailureHandler(status));
        var authority = new Authority();
        var client = new ProjectsClient(http, authority, authority, authority);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => client.DownloadAsync("sample", CancellationToken.None));

        Assert.Equal(status, error.StatusCode);
        Assert.Equal(message, error.Message);
    }

    [Fact]
    public async Task TighteningProjectIsolationSendsTheObservedRevisionAndCannotReverse()
    {
        using var handler = new CaptureHandler();
        using var http = new HttpClient(handler);
        var authority = new Authority();
        var client = new ProjectsClient(http, authority, authority, authority);
        var project = new GaiaProject("p", "Project", null, "default", 8, false, null);

        await client.SaveAsync(project, project.Name, "", "project-only", null, CancellationToken.None);

        Assert.Equal("/api/v1/projects/p", handler.Path);
        Assert.Equal("project-only", handler.Body!["memoryMode"]!.GetValue<string>());
        Assert.Equal(8, handler.Body["expectedRevision"]!.GetValue<int>());
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.SaveAsync(project with { MemoryMode = "project-only" }, project.Name, "", "default", null, CancellationToken.None));
    }

    private sealed class DownloadFailureHandler(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("Private service details") });
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public string? Path { get; private set; }
        public JsonObject? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Path = request.RequestUri!.AbsolutePath;
            Body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!.AsObject();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"id":"new"}""") };
        }
    }

    private sealed class Authority : IGaiaEndpointProvider, IGaiaTokenProvider, IGaiaAuthRefreshHandler
    {
        public string ApiBaseUrl => "https://gaia.test/api/v1";
        public string GetAccessToken() => "fixture-token";
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
}
