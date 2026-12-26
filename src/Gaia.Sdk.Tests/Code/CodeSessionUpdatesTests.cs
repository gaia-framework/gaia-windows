using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    private const string Question = """
        {"id":"abc","title":"Fix time","repository":"Calendar","branch":"develop","host":"Local Docker",
        "model":"qa","state":"running","version":1,"updatedAt":"2026-12-23T12:00:00Z",
        "question":{"id":"q-2","text":"Use local time?","options":["Local","UTC"]},
        "compaction":{"state":"compacting","at":"2026-12-23T12:00:01Z"}}
        """;

    private static readonly string Group = Question.Replace("\"options\":[\"Local\",\"UTC\"]", """
        "options":[],"items":[
            {"id":"a","text":"Which display?","options":["Local","UTC"],"draft":"UTC"},
            {"id":"b","text":"Which day?","options":[],"skipped":true},
            {"id":"c","text":"What about daylight saving?","options":[]}
        ]
        """);

    [Theory]
    [InlineData("running")]
    [InlineData("review")]
    public async Task GroupSendsAllAnswersAndExplicitSkipsInOneRequest(string state)
    {
        using var peer = new Peer(HttpStatusCode.OK, Group.Replace("running", state)) { More = new([Review]) };
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        var session = await api.GetAsync("abc");
        var items = session.Question!.Items!;
        Assert.Equal("UTC", items[0].Draft);
        Assert.True(items[1].Skipped);
        Assert.Null(items[2].Draft);
        var result = await api.AnswerQuestionsAsync(session, [new("a", " UTC "), new("b", Skip: true), new("c", "Use local rules")]);

        Assert.Null(result.Question);
        Assert.Equal(2, peer.Requests.Count);
        Assert.Equal("/api/v1/code/sessions/abc/answer", peer.Requests[1].Path);
        using var payload = JsonDocument.Parse(peer.Requests[1].Body);
        var body = payload.RootElement;
        Assert.Equal("q-2", body.GetProperty("questionId").GetString());
        Assert.Equal(2, body.EnumerateObject().Count());
        var answers = body.GetProperty("answers");
        Assert.Equal(3, answers.GetArrayLength());
        Assert.Equal("a", answers[0].GetProperty("id").GetString());
        Assert.Equal("UTC", answers[0].GetProperty("answer").GetString());
        Assert.False(answers[0].TryGetProperty("skip", out _));
        Assert.Equal("b", answers[1].GetProperty("id").GetString());
        Assert.True(answers[1].GetProperty("skip").GetBoolean());
        Assert.False(answers[1].TryGetProperty("answer", out _));
        Assert.Equal("Use local rules", answers[2].GetProperty("answer").GetString());
    }

    [Fact]
    public async Task RejectIncompleteOrMismatchedGroupsAndNeverRetryAnUnconfirmedSubmission()
    {
        using var peer = new Peer(HttpStatusCode.OK, Group);
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        var session = await api.GetAsync("abc");
        await Assert.ThrowsAsync<ArgumentException>(() => api.SkipQuestionAsync(session));
        await Assert.ThrowsAsync<ArgumentException>(() => api.AnswerQuestionAsync(session, "All"));
        await Assert.ThrowsAsync<ArgumentException>(() => api.AnswerQuestionsAsync(session, [new("a", "1")]));
        foreach (var reply in new CodeQuestionReply[]
        {
            new("a", "1"), new("c", ""), new("c", "   "), new("c"), new("c", "1", true),
            new("c", new string('x', 4001))
        })
        {
            await Assert.ThrowsAsync<ArgumentException>(() =>
                api.AnswerQuestionsAsync(session, [new("a", "1"), new("b", "2"), reply]));
        }

        Assert.Single(peer.Requests);
        await Assert.ThrowsAsync<JsonException>(() =>
            api.AnswerQuestionsAsync(session, [new("a", "1"), new("b", "2"), new("c", "3")]));
        Assert.Equal(2, peer.Requests.Count);
    }

    [Theory]
    [InlineData(false, "running")]
    [InlineData(true, "review")]
    public async Task QuestionRepliesAreScopedToTheDisplayedQuestion(bool skip, string state)
    {
        using var peer = new Peer(HttpStatusCode.OK, Question.Replace("running", state))
        {
            More = new([Review])
        };
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        var session = await api.GetAsync("abc");
        Assert.Equal("UTC", session.Question!.Options[1]);
        Assert.Equal("compacting", session.Compaction!.State);
        var result = skip ? await api.SkipQuestionAsync(session) :
            await api.AnswerQuestionAsync(session, " Use the user's region ");

        Assert.Null(result.Question);
        Assert.Equal("/api/v1/code/sessions/abc/answer", peer.Requests[1].Path);
        using var body = JsonDocument.Parse(peer.Requests[1].Body);
        var fields = body.RootElement;
        Assert.Equal(2, fields.EnumerateObject().Count());
        Assert.Equal("q-2", fields.GetProperty("questionId").GetString());
        if (skip)
            Assert.True(fields.GetProperty("skip").GetBoolean());
        else
            Assert.Equal("Use the user's region", fields.GetProperty("answer").GetString());
    }

    [Fact]
    public async Task StaleRepliesAreNotRetriedAndInvalidInputIsRejectedBeforeSending()
    {
        using var peer = new Peer(HttpStatusCode.OK, Question);
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        var session = await api.GetAsync("abc");
        await Assert.ThrowsAsync<ArgumentException>(() => api.AnswerQuestionAsync(session, new string('x', 4001)));
        await Assert.ThrowsAsync<ArgumentException>(() => api.SkipQuestionAsync(session with { Question = null }));
        await Assert.ThrowsAsync<ArgumentException>(() => api.RenameSessionAsync(session, "name\ncontinued"));
        await Assert.ThrowsAsync<ArgumentException>(() => api.RenameSessionAsync(session, new string('x', 121)));
        await Assert.ThrowsAsync<JsonException>(() => api.AnswerQuestionAsync(session, "Yes"));
        Assert.Equal(2, peer.Requests.Count);
    }

    [Fact]
    public async Task RenameOnlyChangesTheNameAndChecksThePreviousTitle()
    {
        using var peer = new Peer(HttpStatusCode.OK, Question)
        {
            More = new([Review.Replace("Fix time", "Time zones")])
        };
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        var session = await api.GetAsync("abc");
        var renamed = await api.RenameSessionAsync(session, " Time zones ");
        Assert.Equal("Time zones", renamed.Title);
        Assert.Equal("/api/v1/code/sessions/abc/rename", peer.Requests[1].Path);
        using var body = JsonDocument.Parse(peer.Requests[1].Body);
        Assert.Equal(2, body.RootElement.EnumerateObject().Count());
        Assert.Equal("Time zones", body.RootElement.GetProperty("title").GetString());
        Assert.Equal(session.Title, body.RootElement.GetProperty("previousTitle").GetString());
    }

    [Theory]
    [InlineData("{}", false)]
    [InlineData("""{"questions":true,"groupedQuestions":true,"renameSessions":true}""", true)]
    public void SessionFeaturesRequireExplicitAdvertisement(string json, bool enabled)
    {
        var caps = JsonSerializer.Deserialize<CodeCapabilities>(json, JsonSerializerOptions.Web)!;
        Assert.Equal(enabled, caps.Questions);
        Assert.Equal(enabled, caps.GroupedQuestions);
        Assert.Equal(enabled, caps.RenameSessions);
    }

    [Fact]
    public void ActivityIsOptionalAndDistinguishesMissingUsageFromZero()
    {
        const string json = """
            [
              {"prompt":"Earlier","summary":"Done"},
              {"prompt":"Next","summary":"","model":"QA","activity":{
                "id":"attempt-9","status":"running","startedAt":"2026-12-25T19:00:00Z",
                "entries":[{"kind":"progress","text":"Testing","at":"2026-12-25T19:00:12Z"}],
                "inputTokens":0,"omitted":4
              }}
            ]
            """;
        var turns = JsonSerializer.Deserialize<CodeTurn[]>(json, JsonSerializerOptions.Web)!;
        Assert.Null(turns[0].Activity);
        var activity = Assert.IsType<CodeRunActivity>(turns[1].Activity);
        Assert.Null(activity.FinishedAt);
        Assert.Null(activity.OutputTokens);
        Assert.Equal(0, activity.InputTokens);
        Assert.Equal(4, activity.Omitted);
        Assert.Equal(TimeSpan.FromSeconds(12), Assert.Single(activity.Entries).At - activity.StartedAt);
    }

    [Fact]
    public async Task ActivityDetailsRequireAnAdvertisedEntryAndAreFetchedOnDemand()
    {
        var json = Review.Replace("\"version\":2", """
            "version":2,"history":[{"prompt":"Check","summary":"Done","activity":{
              "id":"run","status":"completed","startedAt":"2026-12-25T19:00:00Z",
              "context":{"inputTokens":55,"windowTokens":128,"reservedOutputTokens":8,
                "usableTokens":120,"accuracy":"estimated","at":"2026-12-25T19:00:01Z"},
              "entries":[{"kind":"tool","text":"Edited","at":"2026-12-25T19:00:02Z",
                "operation":"edit","state":"completed","path":"a.js","additions":3,"deletions":1,
                "id":"a02b28c8-c63b-4f3d-abe5-58db2c602f2e","hasDetail":true}]
            }}]
            """, StringComparison.Ordinal);
        using var peer = new Peer(HttpStatusCode.OK, json)
        {
            More = new(["""{"patch":"@@ -1 +1 @@","truncated":true}"""])
        };
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        var activity = Assert.Single((await api.GetAsync("abc")).History!).Activity!;
        Assert.Equal(120, activity.Context!.UsableTokens);
        Assert.Equal("estimated", activity.Context.Accuracy);
        var entry = Assert.Single(activity.Entries);
        Assert.Equal("a.js", entry.Path);
        Assert.Equal(3, entry.Additions);
        Assert.Equal(1, entry.Deletions);
        await Assert.ThrowsAsync<ArgumentException>(() => api.GetActivityDetailAsync("../x", entry));
        await Assert.ThrowsAsync<ArgumentException>(() => api.GetActivityDetailAsync("abc", entry with { Id = ".." }));
        await Assert.ThrowsAsync<ArgumentException>(() => api.GetActivityDetailAsync("abc", entry with { HasDetail = null }));
        await Assert.ThrowsAsync<ArgumentException>(() => api.GetActivityDetailAsync("abc", entry with { Kind = "reasoning" }));
        Assert.Single(peer.Requests);
        var detail = await api.GetActivityDetailAsync("abc", entry);
        Assert.Equal("/api/v1/code/sessions/abc/activity/" + entry.Id, peer.Requests[1].Path);
        Assert.Null(detail.Output);
        Assert.True(detail.Truncated);
        Assert.Equal("@@ -1 +1 @@", detail.Patch);
    }

    [Fact]
    public void TurnHistoryDistinguishesAnsweredSkippedAndLegacyQuestions()
    {
        const string json = """
            [{"prompt":"Check the layout","summary":"Done","clarifications":[
                {"question":"What spacing?","answer":"12 px"},
                {"question":"Change the color?"}
            ]},{"prompt":"Write the docs","summary":"Done"}]
            """;
        var history = JsonSerializer.Deserialize<CodeTurn[]>(json, JsonSerializerOptions.Web)!;
        Assert.Equal("12 px", history[0].Clarifications![0].Answer);
        Assert.Null(history[0].Clarifications![1].Answer);
        Assert.Null(history[1].Clarifications);
    }
}
