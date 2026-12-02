using GaiaDesktop.WinUI.Helpers;
using Xunit;

namespace GaiaDesktop.Tests.Presentation;

public sealed class DialogViewportTests
{
    [Theory]
    [InlineData(1440, 900, 820, 640)]
    [InlineData(640, 600, 544, 400)]
    [InlineData(480, 480, 384, 280)]
    [InlineData(80, 160, 0, 0)]
    public void FormsStayInsideTheAvailableWindow(double width, double height, double expectedWidth, double expectedHeight)
    {
        var bounds = DialogViewport.Constrain(width, height, 820, 640);

        Assert.Equal(expectedWidth, bounds.Width);
        Assert.Equal(expectedHeight, bounds.Height);
    }

    [Fact]
    public void ResizingBackToAWideWindowRestoresThePreferredSize()
    {
        _ = DialogViewport.Constrain(480, 480, 480, 600);
        var bounds = DialogViewport.Constrain(1440, 900, 480, 600);

        Assert.Equal((480d, 600d), bounds);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-1)]
    public void InvalidMeasurementsDoNotProduceUnboundedLayout(double dimension)
    {
        var bounds = DialogViewport.Constrain(dimension, dimension, 480, 600);

        Assert.Equal((0d, 0d), bounds);
    }
}
