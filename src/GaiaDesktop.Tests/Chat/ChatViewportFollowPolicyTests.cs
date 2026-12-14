using GaiaDesktop.Shared.Models.Chat;

namespace GaiaDesktop.Tests;

public sealed class ChatViewportFollowPolicyTests
{
    [Fact]
    public void DecodingAndStreamingFollowLatestWithoutMistakingRepeatedLayoutForScrolling()
    {
        var policy = new ChatViewportFollowPolicy();
        Assert.True(policy.Observe(0, 0));
        Assert.True(policy.Observe(0, 400));
        Assert.False(policy.Observe(0, 400));
        Assert.True(policy.IsFollowingLatest);
        Assert.False(policy.Observe(400, 400));
        Assert.True(policy.Observe(400, 800));
    }

    [Fact]
    public void ScrollingUpIsRespectedUntilReaderReturnsOrSends()
    {
        var policy = new ChatViewportFollowPolicy();
        policy.Observe(400, 400);
        policy.Observe(100, 400);
        Assert.False(policy.IsFollowingLatest);
        Assert.False(policy.Observe(100, 800));
        policy.Observe(785, 800);
        Assert.True(policy.IsFollowingLatest);
        policy.Observe(300, 800);
        policy.FollowLatest();
        Assert.True(policy.Observe(300, 1000));
    }

    [Fact]
    public void UserScrollUpDuringImageGrowthStopsFollowing()
    {
        var policy = new ChatViewportFollowPolicy();
        policy.Observe(400, 400);
        Assert.False(policy.Observe(250, 800));
        Assert.False(policy.IsFollowingLatest);
        Assert.False(policy.Observe(250, 1000));
        policy.Observe(990, 1000);
        Assert.True(policy.IsFollowingLatest);
    }

    [Fact]
    public void LayoutAnchoringForwardDuringGrowthDoesNotPretendTheUserScrolledUp()
    {
        var policy = new ChatViewportFollowPolicy();
        policy.Observe(400, 400);
        Assert.True(policy.Observe(450, 800));
        Assert.True(policy.IsFollowingLatest);
    }

    [Fact]
    public void AsyncScrollMayReachAnEarlierEndWhileTextKeepsGrowing()
    {
        var policy = new ChatViewportFollowPolicy();
        policy.Observe(100, 100);
        policy.Observe(100, 250);
        policy.Observe(100, 350);
        policy.Observe(250, 350);
        Assert.True(policy.IsFollowingLatest);
        Assert.True(policy.Observe(200, 300));
        policy.Observe(150, 300);
        Assert.False(policy.IsFollowingLatest);
        policy.Observe(180, 300);
        Assert.False(policy.IsFollowingLatest);
    }

    [Fact]
    public void SmallOffsetCorrectionsWhileMeasuringBlocksKeepFollowing()
    {
        var policy = new ChatViewportFollowPolicy();
        policy.Observe(15729, 15729);
        Assert.True(policy.Observe(15717, 16310));
        Assert.True(policy.Observe(15715, 16317));
        Assert.True(policy.IsFollowingLatest);
    }

    [Fact]
    public void ExtentShrinkAndInvalidMeasurementsDoNotLoseReaderIntent()
    {
        var policy = new ChatViewportFollowPolicy();
        policy.Observe(400, 400);
        Assert.True(policy.Observe(100, 100));
        Assert.False(policy.Observe(double.NaN, 100));
        Assert.True(policy.IsFollowingLatest);
    }
}
