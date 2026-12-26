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
    [InlineData("""{"questions":true,"renameSessions":true}""", true)]
    public void SessionFeaturesRequireExplicitAdvertisement(string json, bool enabled)
    {
        var caps = JsonSerializer.Deserialize<CodeCapabilities>(json, JsonSerializerOptions.Web)!;
        Assert.Equal(enabled, caps.Questions);
        Assert.Equal(enabled, caps.RenameSessions);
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
