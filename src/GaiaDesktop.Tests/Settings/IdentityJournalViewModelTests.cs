using System.Net;
using System.Net.Http.Json;
using Gaia.Sdk.Core;
using Gaia.Sdk.Identity;
using Gaia.Sdk.Projects;
using GaiaDesktop.Shared.ViewModels.Settings;

namespace GaiaDesktop.Tests;

public sealed class IdentityJournalViewModelTests
{
    [Fact]
    public async Task ConflictRefreshesSettingsAndEntriesWithoutRepeatingTheWrite()
    {
        using var handler = new IdentityHandler();
        using var http = new HttpClient(handler);
        var access = new Access();
        var model = new IdentityJournalViewModel(new IdentityClient(http, access, access, access),
            new ProjectsClient(http, access, access, access));

        await model.InitializeAsync("atlas", CancellationToken.None);

        Assert.Equal(1, model.Settings?.Revision);
        Assert.Equal("Personal", Assert.Single(model.Entries).Scope);

        await model.ApplyModeAsync(IdentityMode.Learn, CancellationToken.None);

        Assert.Equal(2, model.Settings?.Revision);
        Assert.Equal(IdentityMode.Use, model.Settings?.Mode);
        Assert.Equal("Revised by another client", Assert.Single(model.Entries).Content);
        Assert.True(model.CanInteract);
        Assert.Equal(1, handler.Writes);
        Assert.All(handler.IdentityPaths, path => Assert.StartsWith("/api/v1/assistants/atlas/identity", path));
    }

    private sealed class Access : IGaiaEndpointProvider, IGaiaTokenProvider, IGaiaAuthRefreshHandler
    {
        public string ApiBaseUrl => "https://identity.test/api/v1";

        public string GetAccessToken() => "test";

        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);
    }

    private sealed class IdentityHandler : HttpMessageHandler
    {
        public int Writes { get; private set; }

        public List<string> IdentityPaths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/projects", StringComparison.Ordinal))
                return Json(Array.Empty<GaiaProject>());

            IdentityPaths.Add(path);
            if (request.Method == HttpMethod.Put)
            {
                Writes++;
                return Json(new { error = "Another client changed this identity." }, HttpStatusCode.Conflict);
            }

            if (path.EndsWith("/identity", StringComparison.Ordinal))
                return Json(new IdentitySettings(Writes == 0 ? IdentityMode.Off : IdentityMode.Use, true, true, Writes + 1));

            var row = new IdentityJournalEntry("entry", "lesson", Writes == 0 ? "Earlier wording" : "Revised by another client",
                null, "chat", "message", "The longer pause helped.", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
                Writes + 1, false, false, "identity");
            return Json(new IdentityJournalPage([row]));
        }

        private static Task<HttpResponseMessage> Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = JsonContent.Create(body) });
    }
}
