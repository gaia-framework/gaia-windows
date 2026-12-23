using System.Net;
using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Chat;
using Gaia.Sdk.Conversations;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Tests.Conversations;

public sealed class ConversationWindowTests
{
    [Fact]
    public async Task PinsUseDesiredStateAndReturnIndependentSummaryAndReadVersions()
    {
        var server = new Server(async request =>
        {
            Assert.Equal(HttpMethod.Put, request.Method);
            Assert.Equal("/api/v1/conversations/c%2F1/pin", request.RequestUri!.AbsolutePath);
            var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync()).RootElement;
            Assert.True(body.GetProperty("pinned").GetBoolean());
            Assert.Equal(4, body.GetProperty("pinRevision").GetInt64());
            Assert.Equal("client", body.GetProperty("clientMutationId").GetString());
            return """{"id":"c/1","pinnedAt":"2026-12-22T12:30:00Z","pinRevision":"5","summaryVersion":20,"lastReadMessageSequence":7}""";
        });

        var saved = await server.Client.SetPinAsync("c/1", true, 4, "client");
        Assert.Equal(5, saved.PinRevision);
        Assert.Equal(20, saved.SummaryVersion);
        Assert.Equal(7, saved.LastReadMessageSequence);
        Assert.Equal(TimeSpan.Zero, saved.PinnedAt!.Value.Offset);
    }

    [Fact]
    public async Task DecimalSequenceAndSourcesSurvivePageAndMessageConversions()
    {
        var server = new Server(request =>
        {
            Assert.Equal("?limit=5&aroundMessageId=m%2F1&sourceConversationId=chat&answerMessageId=answer",
                request.RequestUri!.Query);
            return Task.FromResult("""
                {"messages":[{"id":"m/1","role":"assistant","sequence":"4000000000","conversationId":"c",
                "conversationSources":[{"conversationId":"earlier","messageId":"m","title":"Earlier discussion"}]}],
                "olderCursor":"a+/b","atLatest":true,"latestMessageSequence":4000000000}
                """);
        });

        var page = await server.Client.GetMessagePageAsync("c", new(Limit: 5, AroundMessageId: "m/1",
            SourceConversationId: "chat", AnswerMessageId: "answer"));
        var row = new ChatMessageDto(Assert.Single(page.Messages)).ToChatMessage();
        Assert.Equal(4000000000, row.Sequence);
        Assert.Equal("m", Assert.Single(row.ConversationSources!).MessageId);
        Assert.Equal("a+/b", page.OlderCursor);
        Assert.True(page.AtLatest);
        Assert.Null(row.WebSources);
    }

    [Fact]
    public async Task ValidatesAnchorsBeforeTransportAndBindsPagingToOriginalOwner()
    {
        Server? owner = null;
        owner = new Server(request =>
        {
            Assert.Equal("?limit=50&includeIntermediate=true&before=a%2B%2Fb", request.RequestUri!.Query);
            owner!.ApiBaseUrl = "https://different.test/";
            return Task.FromResult("""{"messages":[]}""");
        });

        var client = owner.Client;
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetMessagePageAsync("c", new(Before: "a", After: "b")));
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetMessagePageAsync("c", new(SourceConversationId: "chat")));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.GetMessagePageAsync("c", new(Limit: 101)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GetMessagePageAsync("c", new(Before: "a+/b", IncludeIntermediate: true)));
    }

    [Fact]
    public async Task LegacyArraysRemainUsableWithoutPageOrPinFields()
    {
        var client = new Server(request => Task.FromResult(request.RequestUri!.AbsolutePath.EndsWith("messages", StringComparison.Ordinal)
            ? """[{"id":"m"}]""" : """[{"id":"chat"}]""")).Client;
        var row = Assert.Single((await client.GetConversationsAsync()).Conversations);
        Assert.Null(row.PinRevision);
        Assert.Null(row.MessagePagingSupported);
        Assert.Null(Assert.Single(await client.GetMessagesByConversationIdAsync(row.Id)).Sequence);
    }

    private sealed class Server(Func<HttpRequestMessage, Task<string>> response) : HttpMessageHandler, IGaiaEndpointProvider,
        IGaiaTokenProvider, IGaiaAuthRefreshHandler
    {
        public string ApiBaseUrl { get; set; } = "https://gaia.test/api/v1";
        public ConversationsClient Client => new(new HttpClient(this), this, this, this);
        public string GetAccessToken() => "fixture";
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("fixture", request.Headers.Authorization?.Parameter);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(await response(request)) };
        }
    }
}
