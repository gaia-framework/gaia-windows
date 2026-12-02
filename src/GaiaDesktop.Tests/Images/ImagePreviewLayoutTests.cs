using GaiaDesktop.Shared.Models.Image;

namespace GaiaDesktop.Tests;

public sealed class ImagePreviewLayoutTests
{
    [Theory]
    [InlineData(1920, 1032, 1024, 1024)]
    [InlineData(1920, 1032, 2080, 1136)]
    [InlineData(710, 900, 1024, 1024)]
    [InlineData(500, 742, 1024, 1024)]
    [InlineData(500, 400, 512, 2048)]
    [InlineData(1280, 720, 2048, 512)]
    public void ImageAndToolbarFitInsideDialogAndWindow(double rootWidth, double rootHeight, double pixelWidth, double pixelHeight)
    {
        var layout = ImagePreviewLayout.Calculate(rootWidth, rootHeight, pixelWidth, pixelHeight);
        Assert.InRange(layout.Width + 48, 1, rootWidth - 48);
        Assert.InRange(layout.DialogMaxHeight, 1, rootHeight - 48);
        Assert.True(layout.Height + ImagePreviewLayout.ChromeAndToolbarHeight <= layout.DialogMaxHeight);
        Assert.True(layout.Height * pixelWidth / pixelHeight <= layout.Width + .001);
    }

    [Fact]
    public void MaximizedSquareReservesToolbarInsteadOfClippingAtTheDefaultDialogHeight()
    {
        var layout = ImagePreviewLayout.Calculate(1920, 1032, 1024, 1024);
        Assert.Equal(960, layout.DialogMaxHeight);
        Assert.Equal(720, layout.Height);
        Assert.Equal(layout.Width, layout.Height);
    }

    [Fact]
    public void MissingImageDimensionsUseSquareLayout()
    {
        Assert.Equal(ImagePreviewLayout.Calculate(500, 742, 1, 1), ImagePreviewLayout.Calculate(500, 742, 0, 0));
    }
}
