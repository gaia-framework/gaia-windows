using System;
using System.Collections.Generic;
using System.IO;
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
using GaiaDesktop.Shared.ViewModels.Media;
using GaiaDesktop.WinUI.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.ViewManagement;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class MediaLayerDialog : ContentDialog, IDisposable
{
    private const string Address = "https://gaia-layers.local/gaia-layer-editor.html";
    private const int MaxSvgChars = 18 * 1024 * 1024;
    private readonly MediaDto _media;
    private readonly IReadOnlyList<LayerSource> _choices;
    private readonly string? _documentId;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly IEventAggregator _events = App.Current.ServiceHost.Services.GetRequiredService<IEventAggregator>();
    private readonly UISettings _uiSettings = new();
    private FrameworkElement? _owner;
    private LayerDraftKey? _draft;
    private string? _path;
    private bool _ready;
    private bool _dirty;
    private bool _saving;
    private bool _closed;
    private bool _opened;
    private bool _preparing;
    private bool _draftAvailable;
    private string? _pendingExport;

    public MediaLayerDialog(MediaDto media, IReadOnlyList<LayerSource> choices, string? documentId = null)
    {
        _media = media;
        _choices = choices;
        _documentId = documentId;
        InitializeComponent();
        Prompt.MaxLength = LayerSource.MaxPromptLength;

        var save = new KeyboardAccelerator { Key = VirtualKey.S, Modifiers = VirtualKeyModifiers.Control };
        save.Invoked += async (_, args) =>
        {
            if (!_opened) return;
            args.Handled = true;
            await SaveEditsAsync();
        };
        Layout.KeyboardAccelerators.Add(save);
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
            var folder = Path.Combine(ApplicationData.Current.LocalFolder.Path, "LayerDrafts");
            Directory.CreateDirectory(folder);
            _draft = new LayerDraftKey(folder, services.GetRequiredService<IGaiaEndpointProvider>().ApiBaseUrl, user.Id, _media.Id);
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

        var narrow = size.Width < 720;
        Grid.SetColumn(Preparation, narrow ? 0 : 1);
        Grid.SetRow(Preparation, narrow ? 1 : 0);
        Preparation.Width = narrow ? double.NaN : 340;
        Preparation.MaxHeight = narrow ? size.Height * 0.74 : double.PositiveInfinity;
        Preparation.Margin = narrow ? new Thickness(0, 12, -22, 0) : new Thickness(16, 0, -22, 0);
    }

    private void OwnerThemeChanged(FrameworkElement sender, object args) => RequestedTheme = sender.ActualTheme;

    private void ThemeChanged(FrameworkElement sender, object args) => QueuePaletteUpdate();

    private void ColorsChanged(UISettings sender, object args) => QueuePaletteUpdate();

    private void QueuePaletteUpdate() => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, async () =>
    {
        if (!_ready || _closed) return;
        try { await ApplyPalette(); }
        catch (Exception) when (_closed)
        {
            // The dialog closed before the queued palette update ran.
        }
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

    private void UpdateDraftStatus()
    {
        IsPrimaryButtonEnabled = _dirty && !_saving && !_preparing;
        DraftStatus.Text = (_saving, _dirty, _draftAvailable) switch
        {
            (true, _, _) => "Saving edits…",
            (_, true, _) => "Unsaved edits",
            (_, _, true) => "Saved on this device",
            _ when _preparing => "Preparing local draft…",
            _ => "Draft unavailable. Export a copy to keep your work.",
        };

        if (!_dirty && Discard.Visibility == Visibility.Visible)
        {
            Discard.Visibility = Visibility.Collapsed;
            SetStatus("");
        }
    }

    private async void Message(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (_closed || args.Source != Address || _draft == null) return;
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
                    if (!_closed) await ShowPreparationAsync();
                    break;
                case "dirty":
                    _dirty = message.GetProperty("dirty").GetBoolean();
                    UpdateDraftStatus();
                    break;
                case "saveShortcut":
                    await SaveEditsAsync();
                    break;
                case "save":
                    await SaveMessageAsync(message);
                    break;
                case "original":
                    ShowOriginal(true);
                    Return.Focus(FocusState.Keyboard);
                    break;
                case "export":
                    QueueExport(message.GetProperty("format").GetString(), message.GetProperty("data").GetString());
                    break;
                case "exportError":
                    if (_pendingExport == "png") FinishExport("PNG export failed. You can still export the SVG.");
                    break;
            }
        }
        catch (Exception ex)
        {
            if (_closed) return;
            SetStatus(ex.Message);
            if (_saving)
            {
                _saving = false;
                UpdateDraftStatus();
                await Editor.ExecuteScriptAsync("window.gaiaLayers.saveFailed()");
            }
        }
    }

    private async Task SaveMessageAsync(JsonElement message)
    {
        var svg = message.GetProperty("svg").GetString();
        if (svg == null || svg.Length > MaxSvgChars) throw new InvalidDataException("Unsupported layer document.");
        var draftJson = JsonSerializer.Serialize(new { svg, edits = message.GetProperty("edits") });
        await SaveDraft(draftJson);
        if (_closed) return;
        await Editor.ExecuteScriptAsync("window.gaiaLayers.saved()");
        _saving = false;
        if (!_closed) UpdateDraftStatus();
    }

    private async Task SaveDraft(string json)
    {
        string temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temp, json, _lifetime.Token);
            _lifetime.Token.ThrowIfCancellationRequested();
            File.Move(temp, _path!, true);
            _draftAvailable = true;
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
        _opened = true;
        Preparation.Visibility = Visibility.Collapsed;
        PrimaryButtonText = "Save edits";
        SecondaryButtonText = "Export…";
        ShowOriginal(false);
        UpdateDraftStatus();
        SetStatus("");
    }

    private async Task ShowPreparationAsync()
    {
        if (_documentId != null)
        {
            _path = _draft!.GetPath(documentId: _documentId);
            PrimaryButtonText = "Open layers";
            await OpenOrPrepareAsync();
            return;
        }

        SetStatus("");
        Preparation.Visibility = Visibility.Visible;
        ModelPicker.ItemsSource = _choices;
        ModelPicker.SelectedIndex = 0;
        ModelPicker.IsEnabled = _choices.Count > 1;

        if (_choices.Count == 1 && File.Exists(_path))
            await OpenOrPrepareAsync();
    }

    private void ModelChanged(object sender, SelectionChangedEventArgs args)
    {
        if (_draft == null || ModelPicker.SelectedItem is not LayerSource source) return;

        _path = _draft.GetPath(model: source.DraftModel);
        _draftAvailable = File.Exists(_path);
        LayerDescription.Text = source.Description;
        Guidance.Visibility = source.SupportsGuidance && !_draftAvailable ? Visibility.Visible : Visibility.Collapsed;
        PreparationNote.Text = _draftAvailable
            ? "Open your saved edits on this device without preparing layers again."
            : "Preparing layers sends this image to the selected provider and may incur a charge. Edits are saved on this device.";
        PrimaryButtonText = _draftAvailable ? "Open saved edits" : "Prepare layers";
        IsPrimaryButtonEnabled = true;
        SetStatus("");
    }

    private async Task OpenOrPrepareAsync()
    {
        if (_path == null || _preparing || _closed) return;

        _preparing = true;
        Preparation.IsEnabled = false;
        IsPrimaryButtonEnabled = false;
        Working.Visibility = Visibility.Visible;
        SetStatus("Opening layers…");

        try
        {
            if (File.Exists(_path))
            {
                _draftAvailable = true;
                var info = new FileInfo(_path);
                if (info.Length > MaxSvgChars * 7L) throw new InvalidDataException("Layer draft exceeds the supported size.");

                using var draft = JsonDocument.Parse(await File.ReadAllTextAsync(_path, _lifetime.Token));
                await Open(draft.RootElement.GetProperty("svg").GetString()!, draft.RootElement.GetProperty("edits"));
                return;
            }

            var request = LayerRequest();

            var client = App.Current.ServiceHost.Services.GetRequiredService<MediaCreationClient>();
            var svg = await client.PrepareLayerDocumentAsync(request, _lifetime.Token);
            var edits = JsonSerializer.SerializeToElement(new Dictionary<string, object>());
            await Open(svg, edits);
            if (!_closed)
            {
                var prepared = await Editor.ExecuteScriptAsync("window.gaiaLayers.snapshot()");
                if (!_closed) await SaveDraft(prepared);
            }
        }
        catch (Exception ex) { if (!_closed) SetStatus(ex.Message); }
        finally
        {
            _preparing = false;
            if (!_closed)
            {
                Preparation.IsEnabled = true;
                Working.Visibility = Visibility.Collapsed;
                if (_opened) UpdateDraftStatus();
                else IsPrimaryButtonEnabled = true;
            }
        }
    }

    private LayerDocumentRequest LayerRequest()
    {
        // Never turn a missing or expired chat document into a new billable extraction.
        if (_documentId != null) return new(_media.Id) { LayerDocumentId = _documentId };
        if (!_draftAvailable && ModelPicker.SelectedItem is LayerSource source)
        {
            SetStatus("Preparing editable layers…");
            return source.Request(_media.Id, Prompt.Text, EditableText.IsChecked ?? false);
        }

        throw new InvalidDataException("Saved edits are unavailable. Reopen the editor to prepare layers.");
    }

    private async void PrimaryClicked(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        if (!_opened)
        {
            await OpenOrPrepareAsync();
            return;
        }

        await SaveEditsAsync();
    }

    private async Task SaveEditsAsync()
    {
        if (_closed || !_opened || !_dirty || _saving || _preparing) return;

        _saving = true;
        Discard.Visibility = Visibility.Collapsed;
        SetStatus("");
        UpdateDraftStatus();

        try
        {
            if (await Editor.ExecuteScriptAsync("window.gaiaLayers.command('save')") == "true") return;
        }
        catch (Exception ex) { if (!_closed) SetStatus(ex.Message); }
        _saving = false;
        if (!_closed) UpdateDraftStatus();
    }

    private void ExportMenuClicked(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        if (_closed || !_opened || !IsSecondaryButtonEnabled) return;
        if (GetTemplateChild("SecondaryButton") is not Button anchor) return;
        var menu = new MenuFlyout();
        foreach (var format in new[] { "svg", "png" })
        {
            var item = new MenuFlyoutItem
            {
                Text = format == "svg" ? "SVG · Editable layers" : "PNG · Flat image",
                RequestedTheme = ActualTheme,
            };
            item.Click += async (_, _) => await BeginExportAsync(format);
            menu.Items.Add(item);
        }
        menu.ShowAt(anchor);
    }

    private async Task BeginExportAsync(string format)
    {
        if (_closed || !IsSecondaryButtonEnabled) return;
        IsSecondaryButtonEnabled = false;
        _pendingExport = format;
        SetStatus($"Preparing {format.ToUpperInvariant()}…");

        try
        {
            var accepted = await Editor.ExecuteScriptAsync($"window.gaiaLayers.command('{format}')");
            if (accepted != "true" && _pendingExport == format)
                FinishExport("Could not prepare the export. Try again.");
        }
        catch (Exception ex) { if (_pendingExport == format) FinishExport(ex.Message); }
    }

    private void QueueExport(string? format, string? data)
    {
        if (_closed || format is not ("svg" or "png") || format != _pendingExport) return;
        _pendingExport = null;

        if (string.IsNullOrEmpty(data) || data.Length > (format == "svg" ? MaxSvgChars : 192 * 1024 * 1024))
        {
            FinishExport("The exported image is empty or too large.");
            return;
        }

        // A modal Windows picker must run after WebView2 finishes dispatching its callback.
        if (!DispatcherQueue.TryEnqueue(async () => await ExportAsync(format, data)))
            FinishExport("Could not open the save dialog. Try again.");
    }

    private async Task ExportAsync(string format, string data)
    {
        if (_closed) return;
        try
        {
            var saved = await PickAndExportAsync(format, data);
            FinishExport(saved ? $"Exported {format.ToUpperInvariant()}." : "");
        }
        catch (Exception ex) { FinishExport(ex.Message); }
    }

    private void FinishExport(string status)
    {
        _pendingExport = null;
        if (_closed) return;

        IsSecondaryButtonEnabled = true;
        SetStatus(status);
    }

    private async Task<bool> PickAndExportAsync(string format, string data)
    {
        var picker = new FileSavePicker { SuggestedFileName = Path.GetFileNameWithoutExtension(_media.FileName) + "-edited" };
        picker.FileTypeChoices.Add(format.ToUpperInvariant(), new List<string> { "." + format });
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));

        var file = await picker.PickSaveFileAsync();
        if (file == null || _closed) return false;

        var bytes = format == "svg" ? Encoding.UTF8.GetBytes(data) : Convert.FromBase64String(data);
        await FileIO.WriteBytesAsync(file, bytes);

        return true;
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
        catch (Exception) when (token.IsCancellationRequested)
        {
            // The dialog no longer needs the original image.
        }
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
        EditorFooter.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        Editor.IsHitTestVisible = Editor.IsTabStop = !show;
        Editor.Opacity = show ? 0 : 1;
    }

    private void ReturnClicked(object sender, RoutedEventArgs e)
    {
        ShowOriginal(false);
        Editor.Focus(FocusState.Keyboard);
    }

    private void DiscardClicked(object sender, RoutedEventArgs e)
    {
        _dirty = false;
        Hide();
    }

    private void DialogClosing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        if (!_dirty) return;
        args.Cancel = true;
        if (_saving) return;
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
