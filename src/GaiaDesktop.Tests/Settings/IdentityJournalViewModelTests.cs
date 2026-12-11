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

    [Fact]
    public async Task FailedScopeSwitchCannotDisplayPreviousJournalOrChangeHistory()
    {
        using var handler = new IdentityHandler();
        using var http = new HttpClient(handler);
        var access = new Access();
        var model = new IdentityJournalViewModel(new IdentityClient(http, access, access, access),
            new ProjectsClient(http, access, access, access));

        await model.InitializeAsync("atlas", CancellationToken.None);
        await model.LoadChangesAsync(false, CancellationToken.None);
        await model.LoadRevisionsAsync(Assert.Single(model.Entries).Entry, CancellationToken.None);
        Assert.NotEmpty(model.Profile);
        Assert.NotEmpty(model.Revisions);
        Assert.NotEmpty(model.Changes);
        Assert.NotNull(model.LatestReflection);
        Assert.True(model.HasMore && model.HasMoreChanges);

        model.ScopeId = model.ProfileProjectId = "private-project";
        handler.FailReads = true;
        await model.RefreshAsync(CancellationToken.None);

        Assert.Empty(model.Entries);
        Assert.Empty(model.Profile);
        Assert.Empty(model.Changes);
        Assert.Empty(model.Revisions);
        Assert.Null(model.LatestReflection);
        Assert.False(model.JournalLoaded || model.ProfileLoaded || model.ChangesLoaded || model.LatestReflectionLoaded);
        Assert.False(model.HasMore || model.HasMoreChanges);
        Assert.NotEmpty(model.Status);
    }

    [Fact]
    public async Task ForgetReloadsPreviouslyOpenedChangesWithoutRetainingDeletedText()
    {
        using var handler = new IdentityHandler();
        using var http = new HttpClient(handler);
        var access = new Access();
        var model = new IdentityJournalViewModel(new IdentityClient(http, access, access, access),
            new ProjectsClient(http, access, access, access));

        await model.InitializeAsync("atlas", CancellationToken.None);
        await model.LoadChangesAsync(false, CancellationToken.None);
        var entry = Assert.Single(model.Changes).Entry;
        await model.ForgetAsync(entry, CancellationToken.None);

        Assert.Empty(model.Changes);
        Assert.Empty(model.Entries);
        Assert.False(model.HasMoreChanges);
        Assert.Equal(2, handler.ChangesRequests);
    }

    [Fact]
    public async Task UnavailableDeploymentStillAllowsTheOwnerToTurnAnActiveIdentityOff()
    {
        using var handler = new IdentityHandler { Available = false };
        using var http = new HttpClient(handler);
        var access = new Access();
        var model = new IdentityJournalViewModel(new IdentityClient(http, access, access, access),
            new ProjectsClient(http, access, access, access));

        await model.InitializeAsync("atlas", CancellationToken.None);
        Assert.Equal(IdentityMode.Use, model.Settings?.Mode);
        Assert.True(model.CanSelectMode(IdentityMode.Off));
        Assert.False(model.CanSelectMode(IdentityMode.Use));
        Assert.False(model.CanSelectMode(IdentityMode.Learn));

        await model.ApplyModeAsync(IdentityMode.Learn, CancellationToken.None);
        Assert.Equal(0, handler.Writes);
        await model.ApplyModeAsync(IdentityMode.Off, CancellationToken.None);
        Assert.Equal(1, handler.Writes);
        Assert.Equal(IdentityMode.Off, model.Settings?.Mode);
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
        public bool FailReads { get; set; }

        public bool Available { get; init; } = true;
        public int ChangesRequests { get; private set; }
        private bool _forgotten;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/projects", StringComparison.Ordinal))
                return Json(Array.Empty<GaiaProject>());

            IdentityPaths.Add(path);
            if (FailReads) return Json(new { error = "Read unavailable" }, HttpStatusCode.Forbidden);
            if (request.Method == HttpMethod.Delete)
            {
                _forgotten = true;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            }
            if (path.EndsWith("/changes", StringComparison.Ordinal)) ChangesRequests++;
            if (request.Method == HttpMethod.Put)
            {
                Writes++;
                if (!Available) return Json(new IdentitySettings(IdentityMode.Off, false, false, Writes + 1));
                return Json(new { error = "Another client changed this identity." }, HttpStatusCode.Conflict);
            }

            if (path.EndsWith("/identity", StringComparison.Ordinal))
                return Json(new IdentitySettings(Writes == 0 && Available ? IdentityMode.Off : IdentityMode.Use,
                    Available, true, Writes + 1));

            var row = new IdentityJournalEntry("entry", "lesson", Writes == 0 ? "Earlier wording" : "Revised by another client",
                null, "chat", "message", "The longer pause helped.", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
                Writes + 1, false, false, "identity");
            return Json(_forgotten ? new IdentityJournalPage([]) : new IdentityJournalPage([row], "more"));
        }

        private static Task<HttpResponseMessage> Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = JsonContent.Create(body) });
    }
}
