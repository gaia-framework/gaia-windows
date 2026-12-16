using System.Text.Json;
using Gaia.Sdk.Protocol;
using Gaia.Sdk.Protocol.Models;

namespace Gaia.Sdk.Tests;

public sealed class RequestBuilderTests
{
    [Fact]
    public void GeneratedActivityRequestsCarryOpaqueCursorsAndTheReviewedAssignment()
    {
        using var page = ActivityRequests.ListActivity("history", "+/&", 7);
        Assert.Equal("me/activity?section=history&cursor=%2B%2F%26&limit=7", page.RequestUri!.OriginalString);
        using var content = new StringContent("{}");
        using var command = ActivityRequests.CommandDelegation("item", content);
        Assert.Equal(HttpMethod.Post, command.Method);
        Assert.Equal("me/delegations/item/commands", command.RequestUri!.OriginalString);
        Assert.Same(content, command.Content);
    }

    [Fact]
    public void GeneratedDelegationContractsCarryTheBudgetAndAdvertisedReleaseActions()
    {
        var body = new ProposeDelegationBody { Objective = "Track a release", Permission = "review", ChangeLimit = 0 };
        Assert.Equal(0, JsonSerializer.SerializeToElement(body).GetProperty("changeLimit").GetInt32());

        var policy = JsonSerializer.Deserialize<GetDelegationCapabilitiesResponse>("""
            {
              "frozen": false, "policyRevision": 1, "workflows": false, "reminders": false,
              "drafts": false, "enabled": true, "mode": "execute", "context": true, "maxSteps": 16,
              "releases": true, "releaseActions": ["tag"], "resolverAvailable": true,
              "metrics": {
                "pendingNotifications": 1, "oldestPendingSeconds": 2, "retries": 3, "duplicateChangesBlocked": 4,
                "completed": 5, "failed": 6, "uncertain": 7
              }
            }
            """);
        Assert.NotNull(policy);
        Assert.True(policy.Releases);
        Assert.Equal("tag", Assert.Single(policy.ReleaseActions!));
        Assert.Equal(4, policy.Metrics?.DuplicateChangesBlocked);
        Assert.True(policy.ResolverAvailable);
    }

    [Fact]
    public void ExistingSdk4ProtocolSignaturesRemainAvailable()
    {
        using var content = new StringContent("{}");
        Func<HttpContent, HttpRequestMessage> generate = VideosRequests.GenerateVideo;
        using var legacy = generate(content);
        Assert.Equal("videos", legacy.RequestUri!.OriginalString);
        Assert.NotNull(typeof(GaiaProtocolClient).GetMethod("GenerateVideoAsync",
            [typeof(Gaia.Sdk.Protocol.Models.GenerateVideoBody), typeof(CancellationToken)]));
        long? revision = 2;
        using var forget = AdaptiveIdentityRequests.ForgetGaiaIdentityEntry("entry", revision);
        Assert.Equal("me/identity/journal/entry?revision=2", forget.RequestUri!.OriginalString);
    }

    [Fact]
    public void ListMessagesEscapesTheIdAndOmitsAbsentFilters()
    {
        using var request = ConversationsRequests.ListConversationMessages("a/b");
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("conversations/a%2Fb/messages", request.RequestUri!.OriginalString);

        using var filtered = ConversationsRequests.ListConversationMessages("chat", sessionId: "A & B");
        Assert.Equal("conversations/chat/messages?sessionId=A%20%26%20B", filtered.RequestUri!.OriginalString);
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    public void IdentifiersCannotChangeTheRoute(string id) =>
        Assert.Throws<ArgumentException>(() => AssistantsRequests.GetAssistant(id));

    [Fact]
    public void MediaRequestsKeepTheRangeOptionalAndRetainMultipartContent()
    {
        using var whole = MediaRequests.GetSignedMediaContent("ticket");
        Assert.Null(whole.Headers.Range);
        using var part = MediaRequests.GetSignedMediaContent("ticket", range: "bytes=0-1023");
        Assert.Equal("bytes=0-1023", part.Headers.Range!.ToString());

        using var content = new MultipartFormDataContent();
        using var edit = ImagesRequests.EditImages(content, "same-operation");
        Assert.Same(content, edit.Content);
        Assert.Equal("same-operation", Assert.Single(edit.Headers.GetValues("Idempotency-Key")));
    }
}
