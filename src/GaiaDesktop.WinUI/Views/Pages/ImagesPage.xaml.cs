using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using Gaia.Sdk.Media;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Models;
using GaiaDesktop.Shared.ViewModels.Media;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Dto.Media;
using Windows.Media.Playback;
using GaiaDesktop.WinUI.Views.Dialogs;

namespace GaiaDesktop.WinUI.Views.Pages
{
    public sealed partial class ImagesPage : Page
    {
        private const double ExpandedHeaderMinimumWidth = 720;
        private const double WideFilterMinimumWidth = 800;
        private const double CommandLabelMinimumWidth = 490;
        private const double CompactPaddingMaximumWidth = 640;

        private readonly Dictionary<MediaPlayerElement, TypedEventHandler<MediaPlayer, MediaPlayerFailedEventArgs>> _mediaFailureHandlers = new();
        private string? _requestedMediaId;
        private MediaPlaybackDialog? _playbackDialog;
        private bool _active;
        private int _filterRevision;
        private async void SearchChanged(object sender, TextChangedEventArgs e)
        {
            if (!_active) return;
            var revision = ++_filterRevision;
            await Task.Delay(250);
            if (_active && revision == _filterRevision) await ViewModel.LoadAsync();
        }

        private void FilterChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_active) return;
            _filterRevision++;
            DispatcherQueue.TryEnqueue(async () => { if (_active) await ViewModel.LoadAsync(); });
        }

        private HashSet<string> _layerModels = [];
        private static VideoRenderService Renders => App.Current.ServiceHost.Services.GetRequiredService<VideoRenderService>();

        private List<MusicModel> _musicModels = [];
        private static MusicRenderService MusicRenders => App.Current.ServiceHost.Services.GetRequiredService<MusicRenderService>();

        private async void CreateMusicClicked(object sender, RoutedEventArgs e) => await OpenMusicComposerAsync();

        private async Task OpenMusicComposerAsync(MediaDto? edit = null)
        {
            if (_musicModels.Count == 0) return;

            using var dialog = new MusicComposerDialog(_musicModels, edit) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
            await dialog.ShowAsync();
            if (_active) await ViewModel.LoadAsync();
        }

        private async void CreateVideoClicked(object sender, RoutedEventArgs e)
        {
            using var dialog = new VideoComposerDialog { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
            await dialog.ShowAsync();
            if (_active) await ViewModel.LoadAsync();
        }

        private async void UploadClicked(object sender, RoutedEventArgs e)
        {
            try
            {
                if (await LibraryImageUpload.ShowAsync(XamlRoot, ActualTheme, App.Current.ServiceHost.Services.GetRequiredService<MediaCreationClient>()) && _active)
                {
                    App.Current.ServiceHost.Services.GetRequiredService<IInAppNotificationService>().Display("Images saved to the library.");
                    await ViewModel.LoadAsync();
                }
            }
            catch (Exception ex)
            {
                App.Current.ServiceHost.Services.GetRequiredService<IInAppNotificationService>().Display(ex.Message);
            }
        }

        private void EditMenuClicked(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { DataContext: MediaDto media } button) return;
            var menu = new MenuFlyout();
            if (_layerModels.Contains(media.GenerationModel ?? ""))
            {
                var layers = new MenuFlyoutItem { Text = "Edit layers" };
                layers.Click += (_, args) => EditLayersClicked(button, args);
                menu.Items.Add(layers);
            }
            var chat = new MenuFlyoutItem { Text = "Edit in chat" };
            chat.Click += (_, args) => UseImageForEdit_Click(button, args);
            menu.Items.Add(chat);
            menu.ShowAt(button);
        }

        private async void EditLayersClicked(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { DataContext: MediaDto media } || !_layerModels.Contains(media.GenerationModel ?? "")) return;
            using var dialog = new MediaLayerDialog(media) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
            await dialog.ShowAsync();
        }

        private async Task OpenPhotoAsync(object sender)
        {
            if (sender is not FrameworkElement { DataContext: MediaDto { IsImage: true } media }) return;
            using var dialog = new LibraryPhotoDialog(media, ViewModel.Items.Where(i => i.IsImage).ToList())
                { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
            await dialog.ShowAsync();
        }

        private async void OpenPhoto(object sender, TappedRoutedEventArgs e) => await OpenPhotoAsync(sender);

        private void UpdateRenderStatus()
        {
            int videos = Renders.Pending;
            int tracks = MusicRenders.Pending;
            var labels = new List<string>();
            if (videos > 0) labels.Add(videos == 1 ? "1 video" : $"{videos} videos");
            if (tracks > 0) labels.Add(tracks == 1 ? "1 track" : $"{tracks} tracks");
            RenderStatus.Text = $"Generating {string.Join(" and ", labels)}…";
            RenderStatus.Visibility = labels.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RendersChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(async () =>
        {
            if (!_active) return;
            UpdateRenderStatus();
            bool finished = e is MusicRenderChangedEventArgs music ? music.Finished : Renders.Pending == 0;
            if (finished) await ViewModel.LoadAsync();
        });


        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _requestedMediaId = e.Parameter as string;
        }

        public LibraryPageViewModel ViewModel => (LibraryPageViewModel)DataContext;

        private void UseImageForEdit_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { DataContext: MediaDto { IsImage: true } media } || string.IsNullOrWhiteSpace(media.Id)) return;
            var reference = new Gaia.Sdk.Contracts.Dto.Chat.MessageContentItem
            {
                Type = "image", MediaId = media.Id,
                FileName = media.FileName, MimeType = media.MimeType, FileSize = media.FileSize,
            };
            App.Current.ServiceHost.Services.GetRequiredService<GaiaDesktop.Shared.Services.Common.Navigation.INavigationService>()
                .NavigateTo(GaiaDesktop.Shared.Enums.NavigationPageKeys.ChatPage, reference);
        }

        public ImagesPage()
        {
            this.InitializeComponent();

            this.DataContext =
                App.Current.ServiceHost.Services.GetService<LibraryPageViewModel>();
        }

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            UpdateResponsiveLayout(ActualWidth);
            _active = true;
            Renders.Changed -= RendersChanged;
            Renders.Changed += RendersChanged;
            MusicRenders.Changed -= RendersChanged;
            MusicRenders.Changed += RendersChanged;
            UpdateRenderStatus();
            var services = App.Current.ServiceHost.Services;
            _ = DiscoverVideoModelsAsync(services);
            var musicCatalog = DiscoverMusicModelsAsync(services);
            try
            {
                var catalog = await services.GetRequiredService<IModelService>().GetImageModelsAsync();
                _layerModels = catalog.Where(m => m.Capabilities?.SupportsLayerEditor == true).Select(m => m.Id).ToHashSet();
            }
            catch (Exception) { _layerModels.Clear(); }
            if (!_active) return;
            await ViewModel.LoadAsync();
            if (!string.IsNullOrEmpty(_requestedMediaId))
            {
                var requested = _requestedMediaId;
                _requestedMediaId = null;
                await ViewModel.FocusItemAsync(requested);
                if (_active && ViewModel.SelectedItems.FirstOrDefault(m => m.Id == requested) is { } item && (item.IsVideo || item.IsAudio))
                {
                    if (item.IsEditableMusic) await musicCatalog;
                    if (_active) await ShowPlaybackAsync(item);
                }
            }
        }

        private async Task DiscoverMusicModelsAsync(IServiceProvider services)
        {
            try
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                var models = await services.GetRequiredService<MediaCreationClient>().ListMusicModelsAsync(deadline.Token);
                if (!_active) return;

                _musicModels = models.ToList();
                CreateMusic.Visibility = _musicModels.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
                UpdateResponsiveLayout(ActualWidth);
            }
            catch (Exception)
            {
                // Older deployments do not advertise music models.
                if (!_active) return;
                _musicModels = [];
                CreateMusic.Visibility = Visibility.Collapsed;
            }
        }

        private async Task DiscoverVideoModelsAsync(IServiceProvider services)
        {
            try
            {
                var models = await services.GetRequiredService<MediaCreationClient>().ListVideoModelsAsync();
                if (_active) CreateVideo.Visibility = models.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception) { if (_active) CreateVideo.Visibility = Visibility.Collapsed; }
        }

        private void Page_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateResponsiveLayout(e.NewSize.Width);
        }

        private void UpdateResponsiveLayout(double availableWidth)
        {
            var useExpandedHeader = availableWidth >= ExpandedHeaderMinimumWidth + (_musicModels.Count > 0 ? 144 : 0);
            Grid.SetRow(LibraryCommandBar, useExpandedHeader ? 0 : 1);
            Grid.SetColumn(LibraryCommandBar, useExpandedHeader ? 1 : 0);
            Grid.SetColumnSpan(LibraryCommandBar, useExpandedHeader ? 1 : 2);
            LibraryCommandBar.HorizontalAlignment = useExpandedHeader
                ? HorizontalAlignment.Right
                : HorizontalAlignment.Left;
            LibraryCommandBar.DefaultLabelPosition = availableWidth >= CommandLabelMinimumWidth
                ? CommandBarDefaultLabelPosition.Right
                : CommandBarDefaultLabelPosition.Collapsed;

            var useWideFilters = availableWidth >= WideFilterMinimumWidth;
            Grid.SetColumnSpan(FilterBarSearch, useWideFilters ? 1 : 2);
            Grid.SetRow(FilterOptions, useWideFilters ? 0 : 1);
            Grid.SetColumn(FilterOptions, useWideFilters ? 1 : 0);
            Grid.SetColumnSpan(FilterOptions, useWideFilters ? 1 : 2);
            FilterOptions.HorizontalAlignment = useWideFilters
                ? HorizontalAlignment.Right
                : HorizontalAlignment.Stretch;

            RootLayout.Padding = availableWidth <= CompactPaddingMaximumWidth
                ? new Thickness(12)
                : new Thickness(20);
        }

        private async void ImageDeliveryFailed(object sender, ExceptionRoutedEventArgs e)
        {
            if (sender is not FrameworkElement
                {
                    DataContext: MediaDto { IsImage: true } media,
                    Tag: StackPanel statusPanel,
                })
            {
                return;
            }

            SetImageDeliveryFailureState(statusPanel);
            await ViewModel.RefreshItemAsync(media.Id);
        }

        private void ImageDeliveryOpened(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement
                {
                    DataContext: MediaDto { IsImage: true } media,
                    Tag: StackPanel statusPanel,
                })
            {
                statusPanel.Visibility = Visibility.Collapsed;
                ViewModel.MarkItemDeliverySucceeded(media.Id);
            }
        }

        private static void SetImageDeliveryFailureState(StackPanel statusPanel)
        {
            if (statusPanel.FindName("ImageDeliveryProgress") is ProgressRing progress)
            {
                progress.IsActive = false;
                progress.Visibility = Visibility.Collapsed;
            }

            if (statusPanel.FindName("ImageDeliveryStatusTitle") is TextBlock title)
            {
                title.Text = "Media unavailable";
            }

            if (statusPanel.FindName("ImageDeliveryRetryText") is TextBlock retry)
            {
                retry.Visibility = Visibility.Visible;
            }
        }

        private void MediaPlayerLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is not MediaPlayerElement
                {
                    DataContext: MediaDto media,
                    Tag: string expectedType,
                } element
                || media.Type != expectedType
                || _mediaFailureHandlers.ContainsKey(element))
            {
                return;
            }

            TypedEventHandler<MediaPlayer, MediaPlayerFailedEventArgs> handler = (_, _) =>
            {
                DispatcherQueue.TryEnqueue(async () =>
                {
                    if (element.DataContext is MediaDto currentMedia
                        && element.Tag is string currentExpectedType
                        && currentMedia.Type == currentExpectedType)
                    {
                        await ViewModel.RefreshItemAsync(currentMedia.Id);
                    }
                });
            };
            _mediaFailureHandlers[element] = handler;
            element.MediaPlayer.MediaFailed += handler;
        }

        private void MediaPlayerUnloaded(object sender, RoutedEventArgs e)
        {
            if (sender is not MediaPlayerElement element
                || !_mediaFailureHandlers.Remove(element, out var handler))
            {
                return;
            }

            element.MediaPlayer.MediaFailed -= handler;
        }

        private async void DetailsClicked(object sender, RoutedEventArgs e)
        {
            if (_playbackDialog != null || sender is not FrameworkElement { DataContext: MediaDto media }) return;
            if (media.IsImage)
            {
                await OpenPhotoAsync(sender);
                return;
            }

            if (!media.IsAudio && !media.IsVideo)
            {
                var details = new GaiaDesktop.WinUI.Controls.LibraryMediaDetails();
                details.Show(media);
                var scroller = new ScrollViewer
                {
                    Style = (Style)Application.Current.Resources["MediaDialogScrollViewerStyle"],
                    Content = details,
                };
                var fileDialog = new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    RequestedTheme = ActualTheme,
                    Title = "File details",
                    CloseButtonText = (string)Application.Current.Resources["LibraryViewerDoneButtonText"],
                    Content = new Grid { Children = { scroller } },
                };
                GaiaDesktop.WinUI.Common.Behaviors.DialogViewportBehavior.SetContentWidth(fileDialog, 480);
                await fileDialog.ShowAsync();
                return;
            }

            await ShowPlaybackAsync(media);
        }

        private async Task ShowPlaybackAsync(MediaDto media)
        {
            var editable = media.IsEditableMusic && _musicModels.Any(m => m.Id == media.GenerationModel && m.Capabilities.Editing);
            using var dialog = new MediaPlaybackDialog(media)
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                CloseButtonText = (string)Application.Current.Resources["LibraryViewerDoneButtonText"],
            };
            if (editable) dialog.PrimaryButtonText = "Edit track";

            _playbackDialog = dialog;
            ContentDialogResult result;
            try { result = await dialog.ShowAsync(); }
            finally { _playbackDialog = null; }

            if (_active && editable && result == ContentDialogResult.Primary)
                await OpenMusicComposerAsync(media);
        }

        protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
        {
            base.OnNavigatingFrom(e);
            _active = false;
            Renders.Changed -= RendersChanged;
            MusicRenders.Changed -= RendersChanged;
            _playbackDialog?.Hide();
            ViewModel.Dispose();
        }
    }
}
