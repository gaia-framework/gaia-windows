using System.Net;
using System.Net.Http.Json;
using Gaia.Sdk.Core;
using Gaia.Sdk.Identity;

namespace Gaia.Sdk.Tests.Identity;

public sealed class IdentityClientTests
{
    [Theory]
    [InlineData(null, "/api/v1/me/identity")]
    [InlineData("my assistant", "/api/v1/assistants/my%20assistant/identity")]
    public async Task RequestsUseTheChosenIdentityAndPreserveRevisions(string? assistantId, string root)
    {
        var transport = new RecordingHandler();
        using var http = new HttpClient(transport);
        var client = new IdentityClient(http, new Endpoint(), new Token(), new Refresh());

        var settings = await client.GetSettingsAsync(assistantId);
        Assert.Equal(IdentityMode.Off, settings.Mode);
        Assert.True(settings.ConversationLearningEnabled);
        Assert.True(settings.HistoryEnabled);
        Assert.False(settings.ReflectionConfigured);
        Assert.True(settings.Shadow);
        Assert.Equal("running", settings.Worker?.Status);
        Assert.Equal(180000L, settings.Worker?.OldestPendingAgeMs);
        Assert.True(settings.VoiceRoutes!.Managed.SelfMemoryTools);
        Assert.False(settings.VoiceRoutes.Direct.SelfMemoryTools);
        Assert.Equal(IdentityMode.Learn, (await client.SetModeAsync(assistantId, IdentityMode.Learn, settings.Revision)).Mode);
        var journal = await client.ListAsync(assistantId, "slower & quieter", "reflection", "project-one", "page+2",
            author: "owner", from: new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero),
            to: new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.FromHours(2)), status: "retired");
        Assert.Equal("third", journal.NextCursor);
        var entry = Assert.Single(journal.Entries);
        Assert.Equal("reflection", entry.Kind);
        Assert.Equal(7, entry.Revision);
        Assert.True(entry.Pinned);
        Assert.Equal("owner", entry.Author);
        Assert.Equal(TimeSpan.Zero, entry.RecordedAt.Offset);
        Assert.Single((await client.GetProfileAsync(assistantId, "project-one")).Entries);
        Assert.Single((await client.GetRevisionsAsync(assistantId, entry.Id)).Entries);
        await client.ChangeEntryAsync(assistantId, entry.Id, new(entry.Revision, Retired: true));
        Assert.Equal(3, (await client.ReflectAsync(assistantId, null)).Queued);
        await client.ForgetAsync(assistantId, entry.Id, entry.Revision);
        await client.ResetAsync(assistantId);
        Assert.Single((await client.GetChangesAsync(assistantId, "project-one", "change+2")).Entries);
        if (assistantId is not null)
        {
            var shared = await client.ShareLessonAsync(assistantId, entry.Id, entry.Revision);
            Assert.Equal(entry.ProjectId, shared.ProjectId);
            Assert.Equal("""{"revision":7}""", transport.Bodies[^1]);
        }

        var paths = new List<string>
        {
            $"GET {root}",
            $"PUT {root}",
            $"GET {root}/journal?query=slower%20%26%20quieter&kind=reflection&projectId=project-one&cursor=page%2B2&limit=25&author=owner&from=2026-12-01T00%3A00%3A00.000Z&to=2026-12-01T22%3A00%3A00.000Z&status=retired",
            $"GET {root}/profile?projectId=project-one",
            $"GET {root}/journal/entry/revisions",
            $"PATCH {root}/journal/entry",
            $"POST {root}/reflect",
            $"DELETE {root}/journal/entry?revision=7",
            $"DELETE {root}/journal",
            $"GET {root}/changes?projectId=project-one&cursor=change%2B2",
        };
        if (assistantId is not null) paths.Add($"POST {root}/journal/entry/share");
        var detail = await client.GetDetailAsync(assistantId, entry.Id);
        Assert.Equal(entry.Id, detail.Entry.Id);
        Assert.Equal("supports", Assert.Single(detail.Related).Relation);
        Assert.Equal("completed", Assert.Single(detail.Actions).Status);
        paths.Add($"GET {root}/journal/entry");
        foreach (var impact in new[] { await client.GetImpactAsync(assistantId, null), await client.GetImpactAsync(assistantId, entry.Id) })
        {
            Assert.Equal((3, 2, 1), (impact.Entries, impact.DerivedEntries, impact.SharedLessons));
            Assert.True(impact.AffectedTendenciesTruncated);
            Assert.Equal("I pause for feedback.", Assert.Single(impact.AffectedTendencies!).Content);
        }
        paths.Add($"GET {root}/journal/impact");
        paths.Add($"GET {root}/journal/entry/impact");
        Assert.Equal("My previous wording.", entry.PreviousContent);
        Assert.Equal("cause-entry", entry.CauseEntryId);
        Assert.Equal(paths, transport.Paths);
        Assert.Equal("""{"mode":"learn","revision":6}""", transport.Bodies[1]);
        Assert.Equal("""{"revision":7,"retired":true}""", transport.Bodies[5]);
        Assert.Equal("""{"projectId":null}""", transport.Bodies[6]);
    }

    private sealed class Endpoint : IGaiaEndpointProvider
    {
        public string ApiBaseUrl => "https://identity.test/api/v1";
    }

    private sealed class Token : IGaiaTokenProvider
    {
        public string GetAccessToken() => "test";
    }

    private sealed class Refresh : IGaiaAuthRefreshHandler
    {
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private static readonly IdentityJournalEntry Entry = new("entry", "reflection", "I prefer pauses.", "project-one",
            "conversation", "message", "Those pauses work.", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(4), 7,
            true, false, "owner", "My previous wording.", "cause-entry");

        public List<string> Paths { get; } = [];

        public List<string?> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("Bearer test", request.Headers.Authorization?.ToString());
            var path = request.RequestUri!.AbsolutePath;
            Paths.Add($"{request.Method} {request.RequestUri.PathAndQuery}");
            Bodies.Add(request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken));
            if (request.Method == HttpMethod.Delete) return new(HttpStatusCode.NoContent);

            object body = request.Method == HttpMethod.Patch || path.EndsWith("/share", StringComparison.Ordinal) ? Entry
                : path.EndsWith("/identity", StringComparison.Ordinal) ? new
                {
                    mode = request.Method == HttpMethod.Put ? "learn" : "off", revision = 6, available = true, learningAvailable = true,
                    conversationLearningEnabled = true, historyEnabled = true, reflectionConfigured = false, shadow = true,
                    worker = new { status = "running", lastSeenAt = DateTimeOffset.UnixEpoch, oldestPendingAgeMs = 180000 },
                    voiceRoutes = new IdentityVoiceRoutes(new(true, true, true), new(true, true, true), new(false, false, true)),
                }
                : path.EndsWith("/impact", StringComparison.Ordinal) ? new
                {
                    entries = 3, derivedEntries = 2, sharedLessons = 1,
                    affectedTendencies = new[] { new { id = "entry", content = "I pause for feedback." } }, affectedTendenciesTruncated = true,
                }
                : path.EndsWith("/journal/entry", StringComparison.Ordinal)
                    ? new { entry = Entry, related = new[] { new { relation = "supports", entry = Entry } },
                        actions = new[] { new { functionName = "calibrate", status = "completed" } } }
                : path.EndsWith("/reflect", StringComparison.Ordinal) ? new {queued = 3}
                : new {entries = new[] {Entry}, nextCursor = "third"};
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
        }
    }
}
