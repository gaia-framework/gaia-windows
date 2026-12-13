using GaiaDesktop.WinUI.Controls;

namespace GaiaDesktop.Tests;

public sealed class MarkdownLayoutPolicyTests
{
    [Theory]
    [InlineData(4176, 32, true)]
    [InlineData(16_384, 96, true)]
    [InlineData(16_385, 1, false)]
    [InlineData(4096, 97, false)]
    public void NestedLayoutIsBoundedByBothSourceAndBlockCount(int length, int count, bool exact)
        => Assert.Equal(exact, MarkdownLayoutPolicy.MeasureAll(length, count));

    [Fact]
    public void ScrollingBetweenShortAndTallBlocksDoesNotKeepChangingTheExtent()
    {
        var offsets = new MarkdownBlockOffsets();
        offsets.Prepare(200, true);
        offsets.Finish(1, 22);
        offsets.Finish(200, offsets[199] + 737);
        var measured = offsets[200];
        for (int pass = 0; pass < 50; pass++)
        {
            Assert.Equal(0, offsets.IndexAt(21));
            Assert.Equal(1, offsets.IndexAt(22));
            offsets.Finish(1, 22);
            Assert.Equal(199, offsets.IndexAt(measured - 1));
            offsets.Finish(200, offsets[199] + 737);
            Assert.Equal(measured, offsets[200]);
        }
        offsets.Prepare(201, false);
        Assert.Equal(measured, offsets[200]);
        offsets.Prepare(201, true);
        Assert.NotEqual(measured, offsets[200]);
    }
}
