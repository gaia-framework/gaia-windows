using Gaia.Sdk.Contracts.Models.Image;

namespace GaiaDesktop.Shared.Models.Image;

public static class ImageGenerationOptionsPolicy
{
    public static string? Validate(ImageGenerationRequest request, ImageModelCapabilities? capabilities)
    {
        if (request.Operation == "upscale")
            return ValidateUpscale(request, capabilities);

        if (request.Count.HasValue && (request.Count < 1 || request.Count > Math.Min(4, capabilities?.MaxOutputImages ?? 1)))
            return "The image count exceeds this model's advertised limit.";

        if (request.Quality != null && capabilities?.Qualities.Contains(request.Quality) != true)
            return "This model does not support the selected quality.";

        if (request.Background != null && capabilities?.Backgrounds.Contains(request.Background) != true)
            return "This model does not support the selected background.";

        return ValidateFormat(request, capabilities) ?? ValidateSize(request.Size, capabilities);
    }

    private static string? ValidateUpscale(ImageGenerationRequest request, ImageModelCapabilities? capabilities)
    {
        string[] defaults = ["2048x2048", "4096x4096", "8192x8192"];
        var sizes = capabilities?.UpscaleSizes is { Count: > 0 } advertised ? advertised.ToArray() : defaults;

        return sizes.Contains(request.Size) ? null : "Choose an available upscale size.";
    }

    private static string? ValidateFormat(ImageGenerationRequest request, ImageModelCapabilities? capabilities)
    {
        if (request.OutputFormat != null && capabilities?.OutputFormats.Contains(request.OutputFormat) != true)
            return "This model does not support the selected format.";

        if (request.Background == "transparent" && request.OutputFormat == "jpeg")
            return "Transparency requires PNG or WebP.";

        if (request.OutputCompression.HasValue && (request.OutputCompression is < 0 or > 100 || capabilities?.OutputCompression != true || request.OutputFormat is not ("jpeg" or "webp")))
            return "Compression requires JPEG or WebP and a value from 0 to 100.";

        return null;
    }

    private static string? ValidateSize(string? requestedSize, ImageModelCapabilities? capabilities)
    {
        if (requestedSize == null || capabilities?.Sizes.Contains(requestedSize) == true)
            return null;

        var parts = requestedSize.Split('x');
        var size = capabilities?.CustomSize;

        if (size == null || parts.Length != 2 || !int.TryParse(parts[0], out var width) || !int.TryParse(parts[1], out var height)
            || width <= 0 || height <= 0 || size.Multiple <= 0 || width % size.Multiple != 0 || height % size.Multiple != 0
            || Math.Max(width, height) > size.MaxEdge || (double)Math.Max(width, height) / Math.Min(width, height) > size.MaxAspectRatio
            || (long)width * height < size.MinPixels || (long)width * height > size.MaxPixels)
            return "The image size exceeds this model's advertised dimensions or aspect ratio.";

        return null;
    }
}
