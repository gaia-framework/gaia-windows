using Gaia.Sdk.Protocol;

namespace Gaia.Sdk.Tests;

public sealed class RequestBuilderTests
{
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
