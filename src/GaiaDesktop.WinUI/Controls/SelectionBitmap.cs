using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;

namespace GaiaDesktop.WinUI.Controls;

internal static class SelectionBitmap
{
    public static async Task<(WriteableBitmap Preview, int Width, int Height)> ReadSourceAsync(byte[] bytes, long pixelLimit)
    {
        using var stream = new MemoryStream(bytes).AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        if (decoder.FrameCount != 1 || decoder.DecoderInformation.CodecId == BitmapDecoder.PngDecoderId && HasAnimationControl(bytes)
            || decoder.DecoderInformation.CodecId != BitmapDecoder.PngDecoderId
            && decoder.DecoderInformation.CodecId != BitmapDecoder.JpegDecoderId
            && !decoder.DecoderInformation.MimeTypes.Contains("image/webp"))
            throw new InvalidDataException("Select a single-frame PNG, JPEG, or WebP image.");
        var width = checked((int)decoder.OrientedPixelWidth);
        var height = checked((int)decoder.OrientedPixelHeight);
        if (width < 1 || height < 1 || (long)width * height > Math.Min(64_000_000, pixelLimit > 0 ? pixelLimit : 16_822_272))
            throw new InvalidDataException("This image exceeds the supported painted-edit dimensions.");
        var scale = Math.Min(1, 1200d / Math.Max(width, height));
        var transform = new BitmapTransform
        {
            ScaledWidth = (uint)Math.Max(1, Math.Round(decoder.PixelWidth * scale)),
            ScaledHeight = (uint)Math.Max(1, Math.Round(decoder.PixelHeight * scale)),
        };
        var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
        var bitmap = new WriteableBitmap((int)Math.Max(1, Math.Round(width * scale)), (int)Math.Max(1, Math.Round(height * scale)));
        Write(bitmap, pixels.DetachPixelData());
        return (bitmap, width, height);
    }

    private static bool HasAnimationControl(ReadOnlySpan<byte> png)
    {
        // Some Windows PNG codecs only expose the fallback image of an animated PNG.
        for (var offset = 8; offset <= png.Length - 12;)
        {
            var chunk = png[(offset + 4)..(offset + 8)];
            if (chunk.SequenceEqual("acTL"u8)) return true;
            if (chunk.SequenceEqual("IDAT"u8)) return false;
            var length = BinaryPrimitives.ReadUInt32BigEndian(png[offset..]);
            if (length > png.Length - offset - 12) break;
            offset += (int)length + 12;
        }
        return false;
    }

    public static async Task<byte[]> ReadGrayAsync(byte[] png, int width, int height)
    {
        using var stream = new MemoryStream(png).AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(BitmapDecoder.PngDecoderId, stream);
        if (decoder.FrameCount != 1 || (long)decoder.PixelWidth * decoder.PixelHeight > 64_000_000)
            throw new InvalidDataException("The saved painted selection has invalid dimensions.");
        var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight,
            new BitmapTransform { ScaledWidth = (uint)width, ScaledHeight = (uint)height },
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        var rgba = pixels.DetachPixelData();
        var gray = new byte[checked(width * height)];
        for (int i = 0; i < gray.Length; i++) gray[i] = rgba[4 * i];
        return gray;
    }

    public static async Task<byte[]> EncodeAsync(byte[] gray, int width, int height)
    {
        using var result = new MemoryStream();
        using var stream = result.AsRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        // The Windows PNG encoder accepts BGRA8 across supported OS versions.
        var pixels = new byte[checked(gray.Length * 4)];
        for (int i = 0; i < gray.Length; i++)
        {
            pixels[4 * i] = pixels[4 * i + 1] = pixels[4 * i + 2] = gray[i];
            pixels[4 * i + 3] = 255;
        }
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, (uint)width, (uint)height, 96, 96, pixels);
        await encoder.FlushAsync();
        return result.ToArray();
    }

    public static void Tint(WriteableBitmap bitmap, byte[] gray, byte[] rgba)
    {
        for (var i = 0; i < gray.Length; i++)
        {
            var opacity = gray[i] * 3 / 5;
            rgba[i * 4] = (byte)(opacity * .93);
            rgba[i * 4 + 1] = (byte)(opacity * .78);
            rgba[i * 4 + 2] = (byte)(opacity * .12);
            rgba[i * 4 + 3] = (byte)opacity;
        }
        Write(bitmap, rgba);
    }

    private static void Write(WriteableBitmap target, byte[] bytes)
    {
        using var pixels = target.PixelBuffer.AsStream();
        pixels.Write(bytes);
        target.Invalidate();
    }
}
