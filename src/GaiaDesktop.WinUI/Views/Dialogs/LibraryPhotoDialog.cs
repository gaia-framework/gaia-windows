using Gaia.Sdk.Contracts.Dto.Media;
using GaiaDesktop.Shared.Services.Media;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;

namespace GaiaDesktop.WinUI.Views.Dialogs;

internal sealed class LibraryPhotoDialog : ContentDialog, IDisposable
{
    private readonly IEventAggregator _events = App.Current.ServiceHost.Services.GetRequiredService<IEventAggregator>();
    private readonly List<MediaDto> _items;
    private readonly Image _picture = new() { Stretch = Stretch.Uniform };
    private readonly ScrollViewer _zoom = new() { HorizontalAlignment = HorizontalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, ZoomMode = ZoomMode.Enabled, MinZoomFactor = 1, MaxZoomFactor = 4 };
    private readonly GaiaDesktop.WinUI.Controls.LibraryMediaDetails _details = new();
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly Grid _viewport = new();
    private readonly Button _prev = new() { Content = "Previous" };
    private readonly Button _next = new() { Content = "Next" };
    private int _index;
    private int _revision;
    private bool _refreshed;
    private readonly CancellationTokenSource _open = new();

    public LibraryPhotoDialog(MediaDto media, List<MediaDto> items)
    {
        _events.LogoutRequested += Logout;
        _items = items;
        _index = Math.Max(0, items.FindIndex(item => item.Id == media.Id));
        if (_items.Count == 0) _items.Add(media);
        CloseButtonText = (string)Application.Current.Resources["LibraryViewerDoneButtonText"];
        Resources["ContentDialogMaxWidth"] = 1200d;
        var layout = new StackPanel { Spacing = 8 };
        _zoom.Content = _picture;
        layout.Children.Add(new Grid { Children = { _zoom } });
        var bar = new CommunityToolkit.WinUI.Controls.WrapPanel { HorizontalSpacing = 6, VerticalSpacing = 6 };
        void Action(string label, RoutedEventHandler click)
        {
            var button = new Button { Content = label };
            button.Click += click;
            bar.Children.Add(button);
        }
        _prev.Click += (_, _) => Move(-1);
        _next.Click += (_, _) => Move(1);
        bar.Children.Add(_prev);
        bar.Children.Add(_next);
        Action("Zoom", (_, _) => _zoom.ChangeView(null, null, _zoom.ZoomFactor <= _zoom.MinZoomFactor + 0.01f ? 2 : _zoom.MinZoomFactor));
        Action("Save original", async (_, _) => await Save());
        layout.Children.Add(bar);
        layout.Children.Add(_error);
        layout.Children.Add(_details);
        _viewport.Children.Add(new ScrollViewer
        {
            Style = (Style)Application.Current.Resources["MediaDialogScrollViewerStyle"],
            Content = layout,
        });
        Content = _viewport;
        Loaded += (_, _) =>
        {
            ResizeViewer();
            XamlRoot.Changed += RootChanged;
            Display();
        };
        KeyDown += (_, e) =>
        {
            if (e.Key is VirtualKey.Left or VirtualKey.Right)
            {
                Move(e.Key == VirtualKey.Left ? -1 : 1);
                e.Handled = true;
            }
        };
        _picture.ImageOpened += (_, _) =>
        {
            if (_picture.Source is BitmapImage { PixelWidth: > 0, PixelHeight: > 0 } bitmap)
            {
                ResizeViewer();
                _details.Show(_items[_index], bitmap.PixelWidth, bitmap.PixelHeight);
            }
        };
        _picture.ImageFailed += async (_, _) => await RefreshDeliveryAsync();
        Closed += (_, _) => Dispose();
    }

    private void Logout(object? sender, LogoutRequestedEvent args) => DispatcherQueue.TryEnqueue(Hide);

    public void Dispose()
    {
        if (_open.IsCancellationRequested) return;
        if (XamlRoot != null) XamlRoot.Changed -= RootChanged;
        _events.LogoutRequested -= Logout;
        _open.Cancel();
        _open.Dispose();
    }

    private void RootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => ResizeViewer();

    private void ResizeViewer()
    {
        var viewport = GaiaDesktop.WinUI.Helpers.DialogViewport.Constrain(
            XamlRoot.Size.Width, XamlRoot.Size.Height, 980, 1000, verticalChrome: 180);
        _viewport.Width = viewport.Width;
        _viewport.MaxHeight = viewport.Height;
        double contentWidth = viewport.Width;
        double aspect = _picture.Source is BitmapImage { PixelWidth: > 0, PixelHeight: > 0 } image
            ? (double)image.PixelWidth / image.PixelHeight
            : 1.5;
        _zoom.Height = Math.Min(contentWidth / aspect, viewport.Height * 0.64);
        _zoom.Width = Math.Min(contentWidth, _zoom.Height * aspect);
        _picture.Width = _zoom.Width;
        _picture.Height = _zoom.Height;
    }

    private void ShowError(string text)
    {
        _error.Text = text;
        _error.Visibility = Visibility.Visible;
    }

    private void Move(int delta)
    {
        _index = Math.Clamp(_index + delta, 0, _items.Count - 1);
        _revision++;
        _refreshed = false;
        Display();
    }

    private void Display()
    {
        var media = _items[_index];
        _prev.IsEnabled = _index > 0;
        _next.IsEnabled = _index < _items.Count - 1;
        Title = _items.Count > 1 ? $"Image details ({_index + 1} of {_items.Count})" : "Image details";
        _prev.Visibility = _next.Visibility = _items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        _error.Visibility = Visibility.Collapsed;
        _details.Show(media);
        _zoom.ChangeView(0, 0, 1, true);
        _picture.Source = Uri.TryCreate(media.SignedUrl, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" ? new BitmapImage(uri) : null;
        if (_picture.Source == null) _ = RefreshDeliveryAsync();
    }

    private async Task RefreshDeliveryAsync()
    {
        var revision = _revision;
        if (_refreshed) { ShowError("This image is unavailable."); return; }
        _refreshed = true;
        try
        {
            var media = await App.Current.ServiceHost.Services.GetRequiredService<IMediaService>().GetAsync(_items[_index].Id, _open.Token);
            if (_open.IsCancellationRequested || revision != _revision) return;
            _items[_index] = media;
            Display();
        }
        catch (Exception) { if (!_open.IsCancellationRequested && revision == _revision) ShowError("This image is unavailable."); }
    }

    private async Task Save()
    {
        try
        {
            var original = await App.Current.ServiceHost.Services.GetRequiredService<IMediaImageService>().ReadAsync(_items[_index].Id, _open.Token);
            if (_open.IsCancellationRequested) return;
            var picker = new FileSavePicker { SuggestedFileName = Path.GetFileNameWithoutExtension(original.FileName) };
            picker.FileTypeChoices.Add("Image", new List<string> { Path.GetExtension(original.FileName) });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
            var destination = await picker.PickSaveFileAsync();
            if (destination != null && !_open.IsCancellationRequested) await FileIO.WriteBytesAsync(destination, original.Bytes);
        }
        catch (Exception) { if (!_open.IsCancellationRequested) ShowError("Could not save the original image."); }
    }
}
