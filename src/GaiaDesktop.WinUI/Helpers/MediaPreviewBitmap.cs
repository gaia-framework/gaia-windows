using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace GaiaDesktop.WinUI.Helpers;

internal static class MediaPreviewBitmap
{
    public static async Task<BitmapImage> DecodeAsync(byte[] bytes, CancellationToken cancellationToken)
    {
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
        }

        stream.Seek(0);

        var decoder = await BitmapDecoder.CreateAsync(stream);

        if (decoder.PixelWidth is 0 or > 32768 || decoder.PixelHeight is 0 or > 32768 || (long)decoder.PixelWidth * decoder.PixelHeight > 64_000_000)
            throw new InvalidDataException("Image dimensions exceed the preview limit.");

        stream.Seek(0);

        var bitmap = decoder.PixelWidth >= decoder.PixelHeight
            ? new BitmapImage { DecodePixelWidth = 1120 }
            : new BitmapImage { DecodePixelHeight = 1120 };
        await bitmap.SetSourceAsync(stream);
        cancellationToken.ThrowIfCancellationRequested();

        return bitmap;
    }
}
