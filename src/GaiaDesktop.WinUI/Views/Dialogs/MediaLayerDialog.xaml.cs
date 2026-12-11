using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Dto.Media;
using Gaia.Sdk.Core;
using Gaia.Sdk.Media;
using GaiaDesktop.Shared.Services.Auth;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Media;
using GaiaDesktop.WinUI.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI.ViewManagement;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class MediaLayerDialog : ContentDialog, IDisposable
{
    private const string Address = "https://gaia-layers.local/gaia-layer-editor.html";
    private const int MaxSvgChars = 18 * 1024 * 1024;
    private readonly MediaDto _media;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly IEventAggregator _events = App.Current.ServiceHost.Services.GetRequiredService<IEventAggregator>();
    private readonly UISettings _uiSettings = new();
    private FrameworkElement? _owner;
    private string? _path;
    private bool _ready;
    private bool _dirty;
    private bool _saving;
    private bool _closed;

    public MediaLayerDialog(MediaDto media)
    {
        _media = media;
        InitializeComponent();
    }

    private async void DialogLoaded(object sender, RoutedEventArgs args)
    {
        _events.LogoutRequested += Logout;
        try
        {
            SizeEditor();
            XamlRoot.Changed += RootChanged;
            _owner = XamlRoot.Content as FrameworkElement;
            if (_owner != null) _owner.ActualThemeChanged += OwnerThemeChanged;
            ActualThemeChanged += ThemeChanged;
            _uiSettings.ColorValuesChanged += ColorsChanged;
            var services = App.Current.ServiceHost.Services;
            _ = LoadOriginalAsync();
            var user = await services.GetRequiredService<IAuthService>().GetCurrentUserAsync();
            if (_closed) return;
            if (string.IsNullOrWhiteSpace(user.Id)) throw new InvalidDataException("Sign in to open a layer draft.");
            var key = JsonSerializer.Serialize(new[] { services.GetRequiredService<IGaiaEndpointProvider>().ApiBaseUrl, user.Id, _media.Id });
            var folder = Path.Combine(ApplicationData.Current.LocalFolder.Path, "LayerDrafts");
            Directory.CreateDirectory(folder);
            _path = Path.Combine(folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))) + ".json");
            await Editor.EnsureCoreWebView2Async();
            if (_closed) return;
            var core = Editor.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.NavigationStarting += (_, e) => e.Cancel = e.Uri != Address;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.DownloadStarting += (_, e) => e.Cancel = true;
            core.SetVirtualHostNameToFolderMapping("gaia-layers.local", Path.Combine(AppContext.BaseDirectory, "LayerEditor"), CoreWebView2HostResourceAccessKind.DenyCors);
            core.WebMessageReceived += Message;
            Editor.Source = new Uri(Address);
        }
        catch (Exception ex) { if (!_closed) SetStatus(ex.Message); }
    }

    private void RootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => SizeEditor();

    private void SizeEditor()
    {
        var window = XamlRoot.Size;
        var size = DialogViewport.Constrain(window.Width, window.Height, 1080, 850, verticalChrome: window.Height < 680 ? 180 : 210);
        Layout.Width = size.Width;
        Layout.Height = size.Height;
    }

    private void OwnerThemeChanged(FrameworkElement sender, object args) => RequestedTheme = sender.ActualTheme;

    private void ThemeChanged(FrameworkElement sender, object args) => QueuePaletteUpdate();

    private void ColorsChanged(UISettings sender, object args) => QueuePaletteUpdate();

    private void QueuePaletteUpdate() => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, async () =>
    {
        if (!_ready || _closed) return;
        try { await ApplyPalette(); }
        catch (Exception) when (_closed) { }
    });

    private async Task ApplyPalette()
    {
        var colors = new Dictionary<string, string>();
        foreach (Border swatch in ThemePalette.Children)
        {
            if (swatch.Background is not SolidColorBrush brush) continue;
            var color = brush.Color;
            var alpha = (byte)Math.Round(color.A * brush.Opacity);
            colors[(string)swatch.Tag] = $"#{color.R:X2}{color.G:X2}{color.B:X2}{alpha:X2}";
        }
        var scheme = ActualTheme == ElementTheme.Dark ? "dark" : "light";
        // CSSOM changes specific properties on the trusted local page. Keep its strict CSP intact.
        await Editor.ExecuteScriptAsync(
            $"(() => {{ const root = document.documentElement.style; root.colorScheme = '{scheme}';" +
            $"root.fontSize = {JsonSerializer.Serialize(Status.FontSize)} + 'px';" +
            "root.fontFamily = '\"Segoe UI Variable Text\", \"Segoe UI\", sans-serif';" +
            $"for (const [key, value] of Object.entries({JsonSerializer.Serialize(colors)})) root.setProperty(key, value); }})()");
    }

    private void SetStatus(string text)
    {
        Status.Text = text;
        Status.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void Message(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (_closed || args.Source != Address || _path == null) return;
        try
        {
            using var data = JsonDocument.Parse(args.WebMessageAsJson);
            var message = data.RootElement;
            var type = message.GetProperty("type").GetString();
            switch (type)
            {
                case "ready":
                    _ready = true;
                    await ApplyPalette();
                    if (_closed) return;
                    if (File.Exists(_path))
                    {
                        var info = new FileInfo(_path);
                        if (info.Length > MaxSvgChars * 7L) throw new InvalidDataException("Layer draft exceeds the supported size.");
                        using var draft = JsonDocument.Parse(await File.ReadAllTextAsync(_path, _lifetime.Token));
                        await Open(draft.RootElement.GetProperty("svg").GetString()!, draft.RootElement.GetProperty("edits"));
                    }
                    else
                    {
                        SetStatus("Prepare layers using the original image provider. Edits are saved on this device.");
                        Prepare.IsEnabled = true;
                    }
                    break;
                case "dirty":
                    _dirty = message.GetProperty("dirty").GetBoolean();
                    IsPrimaryButtonEnabled = _dirty && !_saving;
                    if (!_dirty) Discard.Visibility = Visibility.Collapsed;
                    break;
                case "save":
                    var svg = message.GetProperty("svg").GetString();
                    if (svg == null || svg.Length > MaxSvgChars) throw new InvalidDataException("Unsupported layer document.");
                    var draftJson = JsonSerializer.Serialize(new { svg, edits = message.GetProperty("edits") });
                    await SaveDraft(draftJson);
                    if (_closed) return;
                    await Editor.ExecuteScriptAsync("window.gaiaLayers.saved()");
                    _saving = false;
                    IsPrimaryButtonEnabled = _dirty;
                    break;
                case "original":
                    ShowOriginal(true);
                    break;
                case "export":
                    await Export(message.GetProperty("format").GetString(), message.GetProperty("data").GetString());
                    break;
            }
        }
        catch (Exception ex)
        {
            if (_closed) return;
            SetStatus(ex.Message);
            if (Prepare.Visibility == Visibility.Visible) Prepare.IsEnabled = true;
            else if (_saving)
            {
                _saving = false;
                IsPrimaryButtonEnabled = _dirty;
                await Editor.ExecuteScriptAsync("window.gaiaLayers.saveFailed()");
            }
        }
    }

    private async Task SaveDraft(string json)
    {
        string temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temp, json, _lifetime.Token);
            _lifetime.Token.ThrowIfCancellationRequested();
            File.Move(temp, _path!, true);
        }
        finally { File.Delete(temp); }
    }

    private async Task Open(string svg, JsonElement edits)
    {
        if (!_ready || _closed || svg.Length > MaxSvgChars) throw new InvalidDataException("Unsupported layer document.");
        var data = JsonSerializer.Serialize(new { svg, edits });
        var success = await Editor.ExecuteScriptAsync($"window.gaiaLayers.open({data})");
        if (_closed) return;
        if (success != "true") throw new InvalidDataException("Unsupported layer document.");
        Prepare.Visibility = Visibility.Collapsed;
        PrimaryButtonText = "Save edits";
        SecondaryButtonText = "Export…";
        ShowOriginal(false);
        SetStatus("");
    }

    private async void PrepareClicked(object sender, RoutedEventArgs e)
    {
        Prepare.IsEnabled = false;
        SetStatus("Preparing editable layers…");
        try
        {
            var svg = await App.Current.ServiceHost.Services.GetRequiredService<MediaCreationClient>().CreateLayerDocumentAsync(_media.Id, _lifetime.Token);
            var edits = JsonSerializer.SerializeToElement(new Dictionary<string, object>());
            await Open(svg, edits);
            if (!_closed)
            {
                var prepared = await Editor.ExecuteScriptAsync("window.gaiaLayers.snapshot()");
                if (!_closed) await SaveDraft(prepared);
            }
        }
        catch (Exception ex) { if (!_closed) SetStatus(ex.Message); }
        finally { if (!_closed) Prepare.IsEnabled = true; }
    }

    private async void SaveClicked(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        if (_closed || !_dirty || _saving) return;
        _saving = true;
        IsPrimaryButtonEnabled = false;
        try
        {
            if (await Editor.ExecuteScriptAsync("window.gaiaLayers.command('save')") == "true") return;
        }
        catch (Exception ex) { if (!_closed) SetStatus(ex.Message); }
        _saving = false;
        if (!_closed) IsPrimaryButtonEnabled = _dirty;
    }

    private void ExportMenuClicked(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        if (GetTemplateChild("SecondaryButton") is not Button anchor) return;
        var menu = new MenuFlyout();
        foreach (var format in new[] { "svg", "png" })
        {
            var item = new MenuFlyoutItem { Text = "Export " + format.ToUpperInvariant(), RequestedTheme = ActualTheme };
            item.Click += async (_, _) =>
            {
                if (_closed) return;
                try { await Editor.ExecuteScriptAsync($"window.gaiaLayers.command('{format}')"); }
                catch (Exception ex) { if (!_closed) SetStatus(ex.Message); }
            };
            menu.Items.Add(item);
        }
        menu.ShowAt(anchor);
    }

    private async Task Export(string? format, string? data)
    {
        if (data == null || format is not ("svg" or "png") || data.Length > (format == "svg" ? MaxSvgChars : 192 * 1024 * 1024))
            throw new InvalidDataException("Unsupported export.");
        var picker = new FileSavePicker { SuggestedFileName = Path.GetFileNameWithoutExtension(_media.FileName) + "-edited" };
        picker.FileTypeChoices.Add(format.ToUpperInvariant(), new List<string> { "." + format });
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
        var file = await picker.PickSaveFileAsync();
        if (file == null || _closed) return;
        var bytes = format == "svg" ? Encoding.UTF8.GetBytes(data) : Convert.FromBase64String(data);
        await FileIO.WriteBytesAsync(file, bytes);
        SetStatus("File exported.");
    }

    private async Task LoadOriginalAsync()
    {
        PreviewStatus.Visibility = PreviewLoading.Visibility = Visibility.Visible;
        PreviewLoading.IsActive = true;
        PreviewMessage.Text = "Loading original image…";
        RetryPreview.Visibility = Visibility.Collapsed;
        var token = _lifetime.Token;
        try
        {
            var media = App.Current.ServiceHost.Services.GetRequiredService<IMediaImageService>();
            var original = await media.ReadAsync(_media.Id, token);
            token.ThrowIfCancellationRequested();
            var bitmap = await MediaPreviewBitmap.DecodeAsync(original.Bytes, token);
            if (_closed || token.IsCancellationRequested) return;
            Original.Source = bitmap;
            PreviewStatus.Visibility = Visibility.Collapsed;
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            PreviewMessage.Text = "The original image could not be loaded.";
            RetryPreview.Visibility = Visibility.Visible;
        }
        finally
        {
            if (!_closed)
            {
                PreviewLoading.IsActive = false;
                PreviewLoading.Visibility = Visibility.Collapsed;
            }
        }
    }

    private async void RetryPreviewClicked(object sender, RoutedEventArgs e) => await LoadOriginalAsync();

    private void ShowOriginal(bool show)
    {
        OriginalView.Visibility = Return.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Editor.IsHitTestVisible = Editor.IsTabStop = !show;
        Editor.Opacity = show ? 0 : 1;
    }

    private void ReturnClicked(object sender, RoutedEventArgs e) => ShowOriginal(false);

    private void DiscardClicked(object sender, RoutedEventArgs e) { _dirty = false; Hide(); }
    private void DialogClosing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        if (!_dirty) return;
        args.Cancel = true;
        SetStatus("Save your edits or discard them to close.");
        Discard.Visibility = Visibility.Visible;
    }

    private void Logout(object? sender, GaiaDesktop.Shared.Events.LogoutRequestedEvent args) =>
        DispatcherQueue.TryEnqueue(() => { _dirty = false; Hide(); });

    private void DialogClosed(ContentDialog sender, ContentDialogClosedEventArgs args) => Dispose();

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        if (XamlRoot != null) XamlRoot.Changed -= RootChanged;
        if (_owner != null) _owner.ActualThemeChanged -= OwnerThemeChanged;
        ActualThemeChanged -= ThemeChanged;
        _uiSettings.ColorValuesChanged -= ColorsChanged;
        _events.LogoutRequested -= Logout;
        _lifetime.Cancel();
        _lifetime.Dispose();
        Original.Source = null;
        if (Editor.CoreWebView2 != null) Editor.CoreWebView2.WebMessageReceived -= Message;
        Editor.Close();
    }
}
