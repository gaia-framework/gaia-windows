using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Models.Media;

namespace GaiaDesktop.Tests;

public sealed class MediaPresentationIdentityTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData(" ", "\t")]
    public void MissingIdsKeepDifferentRecycledItemsDistinct(string? mediaId, string? contentId)
    {
        var first = new MessageContentItem { MediaId = mediaId, ContentItemId = contentId };
        var second = new MessageContentItem { MediaId = mediaId, ContentItemId = contentId };
        Assert.Same(first, MediaPresentationIdentity.Resolve(first));
        Assert.Same(second, MediaPresentationIdentity.Resolve(second));
        Assert.NotEqual(MediaPresentationIdentity.Resolve(first), MediaPresentationIdentity.Resolve(second));
    }

    [Fact]
    public void RealMediaIdWinsAndIgnoresDeliveryRotation()
    {
        var item = new MessageContentItem { MediaId = "media", ContentItemId = "content", Url = "https://fixture.test/one" };
        var identity = MediaPresentationIdentity.Resolve(item);
        item.Url = "https://fixture.test/two";
        Assert.Equal("media", identity);
        Assert.Equal(identity, MediaPresentationIdentity.Resolve(item));
    }

    [Fact]
    public void RealContentIdWinsOverBlankMediaId()
    {
        var item = new MessageContentItem { MediaId = " ", ContentItemId = "content" };
        Assert.Equal("content", MediaPresentationIdentity.Resolve(item));
    }

    [Fact]
    public void OtherDataContextsKeepTheirObjectIdentity()
    {
        var item = new object();
        Assert.Same(item, MediaPresentationIdentity.Resolve(item));
        Assert.Null(MediaPresentationIdentity.Resolve(null));
    }
}
