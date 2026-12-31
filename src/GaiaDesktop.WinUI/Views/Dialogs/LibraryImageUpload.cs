using Gaia.Sdk.Contracts.Dto.Media;
using Gaia.Sdk.Media;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Services.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace GaiaDesktop.WinUI.Views.Dialogs;

internal sealed class LibraryImageUpload
{
    private const int MaxBytes = 20 * 1024 * 1024;
    private readonly StorageFile? _file;
    private readonly byte[]? _bytes;
    private readonly string _mime;
    private readonly string _extension;
    public string Name { get; set; }

    private LibraryImageUpload(string name, string extension, StorageFile? file, byte[]? bytes)
    {
        _extension = extension.ToLowerInvariant();
        _mime = _extension switch
        {
            ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".webp" => "image/webp",
            _ => throw new InvalidDataException("Choose PNG, JPEG, or WebP images."),
        };
        Name = name;
        _file = file;
        _bytes = bytes;
    }

    public static async Task<IReadOnlyList<LibraryImageUpload>> PickAsync()
    {
        var picker = new FileOpenPicker();
        foreach (var extension in new[] { ".png", ".jpg", ".jpeg", ".webp" }) picker.FileTypeFilter.Add(extension);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
        return (await picker.PickMultipleFilesAsync()).Select(FileEntry).ToList();
    }

    internal static LibraryImageUpload FileEntry(StorageFile file) => new(Path.GetFileNameWithoutExtension(file.Name), file.FileType, file, null);

    public static async Task<IReadOnlyList<LibraryImageUpload>> PasteAsync()
    {
        var clipboard = Clipboard.GetContent();
        if (clipboard.Contains(StandardDataFormats.StorageItems))
            return (await clipboard.GetStorageItemsAsync()).OfType<StorageFile>().Select(FileEntry).ToList();
        if (!clipboard.Contains(StandardDataFormats.Bitmap)) throw new InvalidDataException("Copy an image to the clipboard first.");
        using var input = await (await clipboard.GetBitmapAsync()).OpenReadAsync();
        var decoder = await BitmapDecoder.CreateAsync(input);
        if ((long)decoder.PixelWidth * decoder.PixelHeight > 32_000_000)
            throw new InvalidDataException("Clipboard image dimensions are too large.");
        using var bitmap = await decoder.GetSoftwareBitmapAsync();
        using var output = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync();
        if (output.Size > MaxBytes) throw new InvalidDataException("Images must be 20 MB or smaller.");
        output.Seek(0);
        using var reader = new DataReader(output);
        var bytes = new byte[(int)output.Size];
        await reader.LoadAsync((uint)bytes.Length);
        reader.ReadBytes(bytes);
        return new LibraryImageUpload[] { new("Clipboard image", ".png", null, bytes) };
    }

    public async Task<MediaDto> UploadAsync(MediaCreationClient client, CancellationToken token)
    {
        byte[] bytes;
        if (_file != null)
        {
            using var stream = await _file.OpenStreamForReadAsync();
            if (stream.Length is <= 0 or > MaxBytes) throw new InvalidDataException("Images must be 20 MB or smaller.");
            bytes = new byte[checked((int)stream.Length)];
            await stream.ReadExactlyAsync(bytes, token);
        }
        else bytes = _bytes!;
        var name = Path.GetFileName(Name.Trim());
        if (string.IsNullOrWhiteSpace(name)) name = "Image";
        if (!name.EndsWith(_extension, StringComparison.OrdinalIgnoreCase)) name += _extension;
        return await client.UploadImageAsync(bytes, _mime, name, token);
    }

    public static async Task<bool> ShowAsync(XamlRoot root, ElementTheme theme, MediaCreationClient client) =>
        await ShowAsync(root, theme, client, await PickAsync());

    internal static async Task<bool> ShowAsync(XamlRoot root, ElementTheme theme, MediaCreationClient client, IReadOnlyList<LibraryImageUpload> selected)
    {
        var entries = selected.ToList();
        if (entries.Count == 0) return false;
        var form = new StackPanel { Spacing = 12 };
        var errors = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        var scroller = new ScrollViewer
        {
            Style = (Style)Application.Current.Resources["MediaDialogScrollViewerStyle"],
            Content = form,
        };
        var dialog = new ContentDialog
        {
            XamlRoot = root, RequestedTheme = theme, Title = selected.Count == 1 ? "Upload image" : $"Upload {selected.Count} images", CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            PrimaryButtonText = "Save to library",
            Content = new Grid { Children = { scroller } },
        };
        GaiaDesktop.WinUI.Common.Behaviors.DialogViewportBehavior.SetContentWidth(dialog, 480);
        using var lifetime = new CancellationTokenSource();
        var token = lifetime.Token;
        var events = App.Current.ServiceHost.Services.GetRequiredService<IEventAggregator>();
        void Logout(object? sender, LogoutRequestedEvent args)
        {
            lifetime.Cancel();
            dialog.DispatcherQueue.TryEnqueue(dialog.Hide);
        }

        var initialCount = entries.Count;
        var saving = false;
        Populate(form, entries, errors);
        dialog.Closing += (_, args) => args.Cancel = saving && !token.IsCancellationRequested;
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            args.Cancel = true;
            if (saving) return;
            saving = true;
            dialog.IsPrimaryButtonEnabled = scroller.IsEnabled = false;
            List<string> failures;
            try
            {
                failures = await SaveBatchAsync(entries, client, dialog, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            saving = false;
            if (entries.Count == 0) dialog.Hide();
            else
            {
                Populate(form, entries, errors);
                errors.Text = string.Join(Environment.NewLine, failures);
                errors.Visibility = Visibility.Visible;
                dialog.PrimaryButtonText = "Retry remaining";
                dialog.IsPrimaryButtonEnabled = scroller.IsEnabled = true;
            }
        };
        events.LogoutRequested += Logout;
        try
        {
            await dialog.ShowAsync();
            return entries.Count < initialCount && !token.IsCancellationRequested;
        }
        finally
        {
            events.LogoutRequested -= Logout;
            await lifetime.CancelAsync();
        }
    }

    private static async Task<List<string>> SaveBatchAsync(List<LibraryImageUpload> entries, MediaCreationClient client,
        ContentDialog dialog, CancellationToken token)
    {
        var failures = new List<string>();
        var batch = entries.ToArray();
        var position = 0;
        foreach (var entry in batch)
        {
            try
            {
                token.ThrowIfCancellationRequested();
                dialog.PrimaryButtonText = $"Saving {++position} of {batch.Length}…";
                await entry.UploadAsync(client, token);
                entries.Remove(entry);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex) { failures.Add($"{entry.Name}: {ex.Message}"); }
        }
        return failures;
    }

    private static void Populate(StackPanel form, List<LibraryImageUpload> entries, TextBlock errors)
    {
        form.Children.Clear();
        foreach (var entry in entries)
        {
            var name = new TextBox { Header = "Library filename", Text = entry.Name, MaxLength = 160, MinWidth = 0 };
            var fields = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            fields.Children.Add(name);
            fields.Children.Add(new TextBlock { Text = entry._file?.Name ?? "Clipboard image", TextTrimming = TextTrimming.CharacterEllipsis,
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] });
            name.TextChanged += (_, _) => entry.Name = name.Text;
            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            var preview = new Image { Width = 72, Height = 64, Stretch = Microsoft.UI.Xaml.Media.Stretch.UniformToFill };
            var thumbnail = new Border { Child = preview, Width = 72, Height = 64, VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(4) };
            preview.Loaded += async (_, _) =>
            {
                try
                {
                    if (entry._file == null) return;
                    using var thumb = await entry._file.GetThumbnailAsync(Windows.Storage.FileProperties.ThumbnailMode.SingleItem, 96);
                    if (thumb == null) return;
                    var bitmap = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
                    await bitmap.SetSourceAsync(thumb);
                    preview.Source = bitmap;
                }
                catch (Exception) { /* Some formats have no Windows thumbnail handler. */ }
            };
            Grid.SetColumn(fields, 1);
            row.Children.Add(thumbnail);
            row.Children.Add(fields);
            form.Children.Add(row);
        }
        form.Children.Add(errors);
    }
}
