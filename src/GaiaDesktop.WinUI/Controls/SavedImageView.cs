using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.WinUI.Controls;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Model;
using GaiaDesktop.Shared.Models.Image;
using GaiaDesktop.Shared.Services.Media;
using GaiaDesktop.Shared.Services.Models;
using GaiaDesktop.Shared.ViewModels.Media;
using GaiaDesktop.WinUI.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace GaiaDesktop.WinUI.Controls;
/// <summary>A media-ID-owned preview. Delivery URL rotation never resets a decoded bitmap.</summary>
public sealed class SavedImageView : UserControl
{
    public static readonly DependencyProperty MediaProperty = DependencyProperty.Register(nameof(Media), typeof(MessageContentItem), typeof(SavedImageView), new PropertyMetadata(null, Changed));
    public static readonly DependencyProperty ShowActionsProperty = DependencyProperty.Register(nameof(ShowActions), typeof(bool), typeof(SavedImageView), new PropertyMetadata(true, Changed));
    public static readonly DependencyProperty AllowEditProperty = DependencyProperty.Register(nameof(AllowEdit), typeof(bool), typeof(SavedImageView), new PropertyMetadata(true, Changed));
    public static readonly DependencyProperty UseFlyoutPreviewProperty = DependencyProperty.Register(nameof(UseFlyoutPreview), typeof(bool), typeof(SavedImageView), new PropertyMetadata(false));

    public bool UseFlyoutPreview
    {
        get => (bool)GetValue(UseFlyoutPreviewProperty);
        set => SetValue(UseFlyoutPreviewProperty, value);
    }

    public MessageContentItem? Media
    {
        get => (MessageContentItem?)GetValue(MediaProperty);
        set => SetValue(MediaProperty, value);
    }

    public bool ShowActions
    {
        get => (bool)GetValue(ShowActionsProperty);
        set => SetValue(ShowActionsProperty, value);
    }

    public bool AllowEdit
    {
        get => (bool)GetValue(AllowEditProperty);
        set => SetValue(AllowEditProperty, value);
    }

    public event EventHandler<MessageContentItem>? UseForEdit;

    private readonly Image _image = new()
    {
        MaxWidth = 560,
        MaxHeight = 440,
        Stretch = Stretch.Uniform,
        HorizontalAlignment = HorizontalAlignment.Left
    };
    private readonly TextBlock _status = new()
    {
        TextWrapping = TextWrapping.Wrap,
        Visibility = Visibility.Collapsed
    };
    private readonly ProgressRing _progress = new()
    {
        Width = 28,
        Height = 28,
        IsActive = false
    };
    private readonly TextBlock _loadingLabel = new()
    {
        Text = "Loading image…",
        HorizontalAlignment = HorizontalAlignment.Center
    };
    private readonly Border _loadingPlaceholder;
    private readonly TextBlock _metadata = new()
    {
        FontSize = 12,
        Opacity = .75
    };
    private readonly WrapPanel _actions = new()
    {
        HorizontalSpacing = 8,
        VerticalSpacing = 6
    };
    private readonly Button _edit = new()
    {
        Content = "Use for edit",
        MinHeight = 32
    };
    private readonly Button _layers = new() { Content = "Edit layers", Visibility = Visibility.Collapsed };
    private readonly Button _save = new()
    {
        Content = "Save as…",
        MinHeight = 32
    };
    private readonly Button _preview;
    private readonly ImageBrush _selectionBrush = new() { Stretch = Stretch.Uniform };
    private ImageEditPreview? _requestedSelection;
    private bool _selectionErrorVisible;
    private CancellationTokenSource? _maskLoading;
    private CancellationTokenSource? _layerOpening;
    private CancellationTokenSource? _loading;
    private CancellationTokenSource? _exportCancellation;
    private string? _identity;
    private string? _decodedType;
    private Task<List<ModelInfo>>? _layerDiscovery;
    private bool _loaded;
    private bool _exporting;
    private bool _viewing;
    private Flyout? _imageFlyout;
    private MessageContentItem? _observedMedia;

    public SavedImageView()
    {
        HorizontalAlignment = HorizontalAlignment.Left;

        var loadingContent = new StackPanel
        {
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        loadingContent.Children.Add(_progress);
        loadingContent.Children.Add(_loadingLabel);
        _loadingPlaceholder = new Border
        {
            Child = loadingContent,
            Width = 300,
            Height = 160,
            CornerRadius = new CornerRadius(6),
            Visibility = Visibility.Collapsed
        };
        AutomationProperties.SetName(_loadingPlaceholder, "Loading image");
        AutomationProperties.SetLiveSetting(_status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        var picture = new Grid();
        picture.Children.Add(_image);
        picture.Children.Add(new Border { Background = _selectionBrush, IsHitTestVisible = false });
        _preview = new Button
        {
            Content = picture,
            Padding = new Thickness(0),
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetName(_preview, "Enlarge image");
        ToolTipService.SetToolTip(_preview, "Enlarge and zoom image");
        _preview.Click += async (_, _) => await EnlargeAsync();
        _edit.Click += (_, _) =>
        {
            if (Media?.HasSavedImage == true)
                UseForEdit?.Invoke(this, Media);
        };
        _save.Click += async (_, _) => await SaveAsync();

        var flyout = new MenuFlyout();
        var enlargeAction = new MenuFlyoutItem
        {
            Text = "Enlarge image"
        };
        enlargeAction.Click += async (_, _) => await EnlargeAsync();

        var saveAction = new MenuFlyoutItem
        {
            Text = "Save as…"
        };
        saveAction.Click += async (_, _) => await SaveAsync();
        flyout.Items.Add(enlargeAction);
        flyout.Items.Add(saveAction);
        _preview.ContextFlyout = flyout;
        _actions.Children.Add(_layers);
        _actions.Children.Add(_edit);
        _actions.Children.Add(_save);
        _layers.Click += OpenLayers;

        var panel = new StackPanel
        {
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        panel.Children.Add(_loadingPlaceholder);
        panel.Children.Add(_preview);
        panel.Children.Add(_status);
        panel.Children.Add(_actions);
        panel.Children.Add(_metadata);
        Content = panel;
        Loaded += async (_, _) =>
        {
            _loaded = true;
            ObserveMedia();
            await LoadAsync();
        };
        Unloaded += (_, _) =>
        {
            _loaded = false;
            _layerDiscovery = null;
            _layerOpening?.Cancel();
            _imageFlyout?.Hide();
            ObserveMedia();
            _loading?.Cancel();
            ClearSelectionPreview();
            _exportCancellation?.Cancel();
            _progress.IsActive = false;
        };
    }

    private async void OpenLayers(object sender, RoutedEventArgs e)
    {
        if (!_loaded || Media is not { MediaId: { } id } item || _layerOpening != null) return;
        using var cancellation = new CancellationTokenSource();
        _layerOpening = cancellation;
        _layers.IsEnabled = false;
        try
        {
            var services = App.Current.ServiceHost.Services;
            var media = await services.GetRequiredService<IMediaService>().GetAsync(id, cancellation.Token);
            var documentId = item.LayerDocumentId;
            IReadOnlyList<LayerSource> choices = [];

            if (documentId == null)
            {
                var catalog = await services.GetRequiredService<IModelService>().GetImageModelsAsync();
                choices = LayerSource.Choices(catalog, media.GenerationModel, media.MimeType ?? _decodedType);
                if (choices.Count == 0) throw new InvalidDataException("No layer models support this image.");
            }

            if (cancellation.IsCancellationRequested || !_loaded || Media != item || item.MediaId != id) return;

            using var dialog = new Views.Dialogs.MediaLayerDialog(media, choices, documentId) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
            await dialog.ShowAsync();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // The image selection changed while loading its layers.
        }
        catch (Exception)
        {
            if (!_loaded || Media?.MediaId != id) return;
            _status.Text = "Could not open the layer editor.";
            _status.Visibility = Visibility.Visible;
        }
        finally
        {
            _layerOpening = null;
            _layers.IsEnabled = true;
        }
    }

    private async Task UpdateLayerActionAsync()
    {
        _layers.Visibility = Visibility.Collapsed;

        if (!AllowEdit || !ShowActions || Media is not { HasSavedImage: true } item) return;

        if (item.LayerDocumentId != null)
        {
            _layers.Content = "Open layers";
            _layers.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            ToolTipService.SetToolTip(_layers, "Open the layers prepared in chat without a new extraction.");
            _layers.Visibility = Visibility.Visible;
            return;
        }

        _layers.Content = "Edit layers";
        _layers.ClearValue(StyleProperty);
        ToolTipService.SetToolTip(_layers, "Choose a model to separate layers or reopen saved edits.");

        try
        {
            // Delivery URL rotation can refresh a preview repeatedly. Reuse discovery for
            // this loaded image and refresh the catalog when opening the editor.
            var discovery = _layerDiscovery ??= App.Current.ServiceHost.Services
                .GetRequiredService<IModelService>().GetImageModelsAsync();
            var catalog = await discovery;

            if (discovery != _layerDiscovery || !_loaded || Media != item || !AllowEdit || !ShowActions)
                return;

            if (catalog.Count == 0)
                _layerDiscovery = null;
            else if (LayerSource.Choices(catalog, item.GenerationModel, _decodedType ?? item.MimeType).Count > 0)
                _layers.Visibility = Visibility.Visible;
        }
        catch (Exception) { /* Existing saved-image actions remain available when model discovery fails. */ }
    }

    private void ObserveMedia()
    {
        if (!ReferenceEquals(_observedMedia, Media)) _layerOpening?.Cancel();
        if (_observedMedia != null)
            _observedMedia.PropertyChanged -= MediaChanged;

        _observedMedia = _loaded ? Media : null;

        if (_observedMedia != null)
            _observedMedia.PropertyChanged += MediaChanged;
    }

    private void MediaChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MessageContentItem.EditSelection))
        {
            _ = LoadSelectionAsync();
            return;
        }
        if (args.PropertyName is not (nameof(MessageContentItem.MediaId) or nameof(MessageContentItem.Url) or nameof(MessageContentItem.Type)))
            return;

        // A genuine ID may arrive at persistence after a legacy transport preview was decoded.
        // Promote this same item's actions/identity without replacing its bitmap or rereading bytes.
        if (_image.Source != null && _observedMedia?.HasSavedImage == true && (_identity == _observedMedia.Url || _identity == _observedMedia.MediaId))
        {
            _identity = _observedMedia.MediaId;
            _save.Visibility = Visibility.Visible;
            _edit.Visibility = AllowEdit ? Visibility.Visible : Visibility.Collapsed;
            _edit.IsEnabled = true;
            _save.IsEnabled = !_exporting;
            _ = UpdateLayerActionAsync();
        }
        else if (_loaded)
            _ = LoadAsync();
    }

    private static void Changed(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        var view = (SavedImageView)target;
        view.ObserveMedia();
        view._actions.Visibility = view.ShowActions ? Visibility.Visible : Visibility.Collapsed;
        view._metadata.Visibility = view.ShowActions ? Visibility.Visible : Visibility.Collapsed;
        view._image.MaxWidth = view.ShowActions ? 560 : 80;
        view._image.MaxHeight = view.ShowActions ? 440 : 80;
        view._loadingPlaceholder.Width = view.ShowActions ? 300 : 64;
        view._loadingPlaceholder.Height = view.ShowActions ? 160 : 64;
        view._loadingLabel.Visibility = view.ShowActions ? Visibility.Visible : Visibility.Collapsed;

        if (view._loaded)
            _ = view.LoadAsync();
    }

    private async Task LoadAsync()
    {
        var identity = !string.IsNullOrWhiteSpace(Media?.MediaId) ? Media.MediaId : Media?.Url;

        if (Media?.Type != "image" || string.IsNullOrWhiteSpace(identity))
        {
            ResetPreview();

            return;
        }

        if (_identity == identity && (_image.Source != null || _loading is { IsCancellationRequested: false }))
        {
            await RefreshPreviewActionsAsync();
            return;
        }

        _loading?.Cancel();
        ClearSelectionPreview();

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        _loading = cancellation;
        _identity = identity;
        BeginPreview();

        try
        {
            await ShowPreviewAsync(cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            if (_loaded && ReferenceEquals(_loading, cancellation))
                ShowUnavailable();
        }
        catch (Exception)
        {
            if (ReferenceEquals(_loading, cancellation))
                ShowUnavailable();
        }
        finally
        {
            FinishPreviewLoad(cancellation);
        }
    }

    private async Task RefreshPreviewActionsAsync()
    {
        if (_image.Source != null) _ = UpdateLayerActionAsync();
        if (_image.Source != null && !Equals(_requestedSelection, Media?.EditSelection))
            await LoadSelectionAsync();
    }

    private void FinishPreviewLoad(CancellationTokenSource cancellation)
    {
        if (!ReferenceEquals(_loading, cancellation)) return;

        _loading = null;
        _progress.IsActive = false;
        _loadingPlaceholder.Visibility = Visibility.Collapsed;
    }

    private void BeginPreview()
    {
        _layers.Visibility = Visibility.Collapsed;
        _layerDiscovery = null;
        _decodedType = null;
        _image.Source = null;
        _metadata.Text = string.Empty;
        _actions.Visibility = _metadata.Visibility = ShowActions ? Visibility.Visible : Visibility.Collapsed;
        _edit.IsEnabled = false;
        _save.IsEnabled = false;
        _status.Visibility = Visibility.Collapsed;
        _preview.Visibility = Visibility.Collapsed;
        _loadingPlaceholder.Visibility = Visibility.Visible;
        _progress.IsActive = true;
        _save.Visibility = Media?.HasSavedImage == true ? Visibility.Visible : Visibility.Collapsed;
        _edit.Visibility = AllowEdit ? _save.Visibility : Visibility.Collapsed;
    }

    private async Task ShowPreviewAsync(CancellationToken token)
    {
        if (Media?.HasSavedImage != true)
        {
            // Legacy URL-only images remain viewable, without pretending to be saved references.
            if (Media?.ImageDeliveryUri is not { } uri)
                throw new InvalidDataException("Missing image address.");

            var file = await App.Current.ServiceHost.Services.GetRequiredService<IMediaImageService>().ReadLegacyAsync(uri, token);
            var bitmap = await MediaPreviewBitmap.DecodeAsync(file.Bytes, token);
            token.ThrowIfCancellationRequested();
            _decodedType = file.MimeType;
            _image.Source = bitmap;
            _metadata.Text = $"{file.MimeType} · {file.Bytes.Length / 1024d:0.#} KB";
        }
        else
        {
            var file = await App.Current.ServiceHost.Services.GetRequiredService<IMediaImageService>().ReadAsync(Media.MediaId!, token);
            var bitmap = await MediaPreviewBitmap.DecodeAsync(file.Bytes, token);
            token.ThrowIfCancellationRequested();
            _image.Source = bitmap;
            _metadata.Text = $"{file.MimeType} · {file.Bytes.Length / 1024d:0.#} KB";
            _edit.IsEnabled = true;
            _save.IsEnabled = true;
            _decodedType = file.MimeType;
            _ = UpdateLayerActionAsync();
        }

        // Decoding already succeeded. A timeout must not hide the committed bitmap,
        // but a reset or a replacement during a UI callback owns the preview now.
        if (_loading?.Token != token)
            return;

        _preview.Visibility = Visibility.Visible;
        await LoadSelectionAsync();
    }

    private async Task LoadSelectionAsync()
    {
        ClearSelectionPreview();
        if (!_loaded || Media?.EditSelection is not { } selection || _image.Source is not BitmapSource source)
            return;

        _requestedSelection = selection;
        using var cancellation = new CancellationTokenSource();
        _maskLoading = cancellation;
        try
        {
            byte[] bytes;
            const string prefix = "data:image/png;base64,";
            if (selection.MaskUrl?.StartsWith(prefix, StringComparison.Ordinal) == true && selection.MaskUrl.Length <= 45_000_000)
                bytes = Convert.FromBase64String(selection.MaskUrl[prefix.Length..]);
            else if (!string.IsNullOrEmpty(selection.MaskMediaId))
                bytes = (await App.Current.ServiceHost.Services.GetRequiredService<IMediaImageService>()
                    .ReadAsync(selection.MaskMediaId, cancellation.Token)).Bytes;
            else return;
            var scale = Math.Min(1, (ShowActions ? 900d : 104d) / Math.Max(1, Math.Max(source.PixelWidth, source.PixelHeight)));
            var width = Math.Max(1, (int)Math.Round(source.PixelWidth * scale));
            var height = Math.Max(1, (int)Math.Round(source.PixelHeight * scale));
            var gray = await SelectionBitmap.ReadGrayAsync(bytes, width, height);
            cancellation.Token.ThrowIfCancellationRequested();
            if (!Equals(selection, Media?.EditSelection)) return;
            var bitmap = new WriteableBitmap(width, height);
            SelectionBitmap.Tint(bitmap, gray, new byte[width * height * 4]);
            _selectionBrush.ImageSource = bitmap;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // A different image now owns the selection.
        }
        catch (Exception)
        {
            if (cancellation.IsCancellationRequested || !Equals(selection, Media?.EditSelection))
                return;

            _selectionErrorVisible = true;
            _status.Text = "Painted selection preview is unavailable.";
            _status.Visibility = Visibility.Visible;
        }
        finally
        {
            if (ReferenceEquals(_maskLoading, cancellation)) _maskLoading = null;
        }
    }

    private void ClearSelectionPreview()
    {
        _maskLoading?.Cancel();
        _maskLoading = null;
        _requestedSelection = null;
        _selectionBrush.ImageSource = null;

        if (_selectionErrorVisible)
        {
            _selectionErrorVisible = false;
            _status.Text = string.Empty;
            _status.Visibility = Visibility.Collapsed;
        }
    }

    private void ResetPreview()
    {
        _layers.Visibility = Visibility.Collapsed;
        _layerDiscovery = null;
        _loading?.Cancel();
        _loading = null;
        _exportCancellation?.Cancel();
        _identity = null;
        _image.Source = null;
        ClearSelectionPreview();
        _metadata.Text = _status.Text = string.Empty;
        _edit.IsEnabled = _save.IsEnabled = false;
        _actions.Visibility = _metadata.Visibility = _status.Visibility = Visibility.Collapsed;
        _preview.Visibility = _loadingPlaceholder.Visibility = Visibility.Collapsed;
        _progress.IsActive = false;
    }

    private void ShowUnavailable()
    {
        _status.Text = ShowActions ? "Image unavailable. Reopen the conversation to try again." : "Unavailable";
        _status.Visibility = Visibility.Visible;
    }

    private async Task EnlargeAsync()
    {
        if (_image.Source == null || _viewing || XamlRoot == null)
            return;

        _viewing = true;

        var root = XamlRoot;
        var enlarged = new Image
        {
            Source = _image.Source,
            Stretch = Stretch.Uniform
        };
        var enlargedLayers = new Grid();
        enlargedLayers.Children.Add(enlarged);
        var enlargedMask = new Border { Background = _selectionBrush, IsHitTestVisible = false };
        enlargedLayers.Children.Add(enlargedMask);
        var zoom = new ScrollViewer
        {
            Content = enlargedLayers,
            ZoomMode = ZoomMode.Enabled,
            MinZoomFactor = 1,
            MaxZoomFactor = 8,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        AutomationProperties.SetName(zoom, "Image preview. Pinch or use the zoom buttons to enlarge.");

        var controls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var smaller = new Button
        {
            Content = new SymbolIcon(Symbol.ZoomOut),
            MinWidth = 36,
            MinHeight = 36
        };
        var fit = new Button
        {
            Content = "Fit",
            MinHeight = 36
        };
        var larger = new Button
        {
            Content = new SymbolIcon(Symbol.ZoomIn),
            MinWidth = 36,
            MinHeight = 36
        };
        AutomationProperties.SetName(smaller, "Zoom out");
        AutomationProperties.SetName(larger, "Zoom in");
        ToolTipService.SetToolTip(smaller, "Zoom out");
        ToolTipService.SetToolTip(larger, "Zoom in");
        ToolTipService.SetToolTip(fit, "Fit the whole image");
        smaller.Click += (_, _) => zoom.ChangeView(null, null, Math.Max(1, zoom.ZoomFactor / 1.5f), true);
        larger.Click += (_, _) => zoom.ChangeView(null, null, Math.Min(8, zoom.ZoomFactor * 1.5f), true);
        fit.Click += (_, _) => zoom.ChangeView(0, 0, 1, true);
        controls.Children.Add(smaller);
        controls.Children.Add(fit);
        controls.Children.Add(larger);
        if (Media?.EditSelection != null)
        {
            var toggle = new CheckBox { Content = "Show selection", IsChecked = true };
            toggle.Checked += (_, _) => enlargedMask.Visibility = Visibility.Visible;
            toggle.Unchecked += (_, _) => enlargedMask.Visibility = Visibility.Collapsed;
            controls.Children.Add(toggle);
        }

        var panel = new StackPanel
        {
            Spacing = 12
        };
        panel.Children.Add(zoom);
        panel.Children.Add(controls);

        if (UseFlyoutPreview || IsInsideDialog())
        {
            // Activity already owns a ContentDialog. A native flyout keeps that dialog,
            // its task selection and approval state intact while the image is enlarged.
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var preview = new Flyout
            {
                Content = panel
            };
            var presenterStyle = new Style(typeof(FlyoutPresenter));
            presenterStyle.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, double.PositiveInfinity));
            presenterStyle.Setters.Add(new Setter(FrameworkElement.MaxHeightProperty, double.PositiveInfinity));
            presenterStyle.Setters.Add(new Setter(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled));
            presenterStyle.Setters.Add(new Setter(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled));
            preview.FlyoutPresenterStyle = presenterStyle;

            var close = new Button
            {
                Content = "Close image preview",
                HorizontalAlignment = HorizontalAlignment.Center
            };
            close.Click += (_, _) => preview.Hide();
            panel.Children.Add(close);
            void ResizePreview()
            {
                var source = _image.Source as BitmapSource;
                var layout = ImagePreviewLayout.Calculate(root.Size.Width, Math.Max(200, root.Size.Height - 100), source?.PixelWidth ?? 0, source?.PixelHeight ?? 0);
                zoom.Width = enlarged.Width = layout.Width;
                zoom.Height = enlarged.Height = layout.Height;
            }

            void ResizeFlyout(XamlRoot sender, XamlRootChangedEventArgs args) => ResizePreview();
            preview.Closed += (_, _) => closed.TrySetResult();
            root.Changed += ResizeFlyout;
            _imageFlyout = preview;

            try
            {
                ResizePreview();
                preview.ShowAt(_preview);
                await closed.Task;
            }
            finally
            {
                root.Changed -= ResizeFlyout;
                _imageFlyout = null;
                _viewing = false;

                if (_loaded)
                    _preview.Focus(FocusState.Programmatic);
            }

            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            RequestedTheme = ActualTheme,
            Title = "Image preview",
            Content = panel,
            CloseButtonText = "Close"
        };
        dialog.Resources["ContentDialogMinWidth"] = 0d;
        void Resize()
        {
            var source = _image.Source as BitmapSource;
            var layout = ImagePreviewLayout.Calculate(root.Size.Width, root.Size.Height, source?.PixelWidth ?? 0, source?.PixelHeight ?? 0);
            // ContentDialog otherwise caps itself at its theme default, clipping a desktop-sized
            // fixed viewport and the toolbar beneath it. Bound both from the same height budget.
            dialog.Resources["ContentDialogMaxHeight"] = layout.DialogMaxHeight;
            dialog.Resources["ContentDialogMaxWidth"] = layout.Width + 48;

            if (zoom.Width == layout.Width && zoom.Height == layout.Height)
                return;

            zoom.Width = enlarged.Width = layout.Width;
            zoom.Height = enlarged.Height = layout.Height;
            zoom.ChangeView(0, 0, 1, true);
        }

        void RootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Resize();
        Resize();
        root.Changed += RootChanged;

        try
        {
            await dialog.ShowAsync();
        }
        catch (Exception)
        {
            _status.Text = "Close the current dialog before opening the image preview.";
            _status.Visibility = Visibility.Visible;
        }
        finally
        {
            root.Changed -= RootChanged;
            _viewing = false;
        }
    }

    private async Task SaveAsync()
    {
        if (_exporting || Media?.HasSavedImage != true)
            return;

        _exporting = true;
        _save.IsEnabled = false;

        // Media reads already have a bounded service deadline. A user's time in the native
        // picker is not a network operation and must not silently expire a prepared export.
        using var cancellation = new CancellationTokenSource();
        _exportCancellation = cancellation;

        try
        {
            var file = await App.Current.ServiceHost.Services.GetRequiredService<IMediaImageService>().ReadAsync(Media.MediaId!, cancellation.Token);
            await MediaPreviewBitmap.DecodeAsync(file.Bytes, cancellation.Token);

            var picker = new FileSavePicker
            {
                SuggestedFileName = Path.GetFileNameWithoutExtension(file.FileName)
            };
            picker.FileTypeChoices.Add("Image", new List<string> { Path.GetExtension(file.FileName) });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));

            var destination = await picker.PickSaveFileAsync();
            cancellation.Token.ThrowIfCancellationRequested();

            if (destination != null)
                await FileIO.WriteBytesAsync(destination, file.Bytes);
        }
        catch (OperationCanceledException)
        {
            // Dismissing the file picker cancels saving.
        }
        catch (Exception)
        {
            _status.Text = "Could not save this image. Try again.";
            _status.Visibility = Visibility.Visible;
        }
        finally
        {
            _exportCancellation = null;
            _exporting = false;
            _save.IsEnabled = _image.Source != null;
        }
    }

    private bool IsInsideDialog()
    {
        for (DependencyObject? parent = VisualTreeHelper.GetParent(this); parent != null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is ContentDialog) return true;
        return false;
    }

}
