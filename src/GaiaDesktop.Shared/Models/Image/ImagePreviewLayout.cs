namespace GaiaDesktop.Shared.Models.Image;

/// <summary>Bounds the image and reserves native dialog chrome and a separate zoom toolbar.</summary>
public readonly record struct ImagePreviewLayout(double Width, double Height, double DialogMaxHeight)
{
    // Title/footer, theme content padding, and the 36px toolbar with its 12px gap.
    public const double ChromeAndToolbarHeight = 240;

    public static ImagePreviewLayout Calculate(double rootWidth, double rootHeight, double pixelWidth, double pixelHeight)
    {
        var dialogHeight = Math.Clamp(rootHeight - 48, 280, 960);
        var maxWidth = Math.Clamp(rootWidth - 96, 160, 1040);
        var maxHeight = dialogHeight - ChromeAndToolbarHeight;
        var ratio = pixelWidth > 0 && pixelHeight > 0 && double.IsFinite(pixelWidth / pixelHeight)
            ? pixelWidth / pixelHeight : 1;
        var imageWidth = Math.Min(maxWidth, maxHeight * ratio);
        var height = imageWidth / ratio;
        return new(Math.Min(maxWidth, Math.Max(232, imageWidth)), height, dialogHeight);
    }
}
