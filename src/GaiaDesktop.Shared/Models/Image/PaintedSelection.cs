namespace GaiaDesktop.Shared.Models.Image;

/// <summary>A session-only selection on the original, EXIF-oriented pixel grid.</summary>
public sealed record PaintedSelection(string SourceId, string Model, int Width, int Height, byte[] Png);

public readonly record struct MaskPoint(double X, double Y);

public static class MaskBrush
{
    /// <summary>Rasterize a round brush between pixel-space sample positions, including a single tap.</summary>
    public static void Draw(byte[] pixels, int width, int height, MaskPoint start, MaskPoint end, double diameter, bool erase)
    {
        var radius = Math.Max(.5, diameter / 2);
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var length = dx * dx + dy * dy;
        var yMin = Math.Clamp((int)Math.Floor(Math.Min(start.Y, end.Y) - radius - 1), 0, height);
        var yMax = Math.Clamp((int)Math.Ceiling(Math.Max(start.Y, end.Y) + radius + 1), 0, height);
        for (var y = yMin; y < yMax; y++)
        {
            // Only scan the slice of a stroke within brush reach of this row.
            var first = dy == 0 ? 0 : Math.Clamp((y + .5 - radius - 1 - start.Y) / dy, 0, 1);
            var last = dy == 0 ? 1 : Math.Clamp((y + .5 + radius + 1 - start.Y) / dy, 0, 1);
            var a = start.X + first * dx;
            var b = start.X + last * dx;
            var xMin = Math.Clamp((int)Math.Floor(Math.Min(a, b) - radius - 1), 0, width);
            var xMax = Math.Clamp((int)Math.Ceiling(Math.Max(a, b) + radius + 1), 0, width);
            for (var x = xMin; x < xMax; x++)
            {
                var t = length == 0 ? 0 : Math.Clamp(((x + .5 - start.X) * dx + (y + .5 - start.Y) * dy) / length, 0, 1);
                var offX = x + .5 - start.X - t * dx;
                var offY = y + .5 - start.Y - t * dy;
                var alpha = (byte)Math.Round(255 * Math.Clamp(radius + .5 - Math.Sqrt(offX * offX + offY * offY), 0, 1));
                var i = y * width + x;
                pixels[i] = erase ? Math.Min(pixels[i], (byte)(255 - alpha)) : Math.Max(pixels[i], alpha);
            }
        }
    }
}
