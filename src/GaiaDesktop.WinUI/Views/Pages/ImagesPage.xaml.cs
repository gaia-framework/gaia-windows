using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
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
using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Dto.Media;
using Windows.Media.Playback;
using GaiaDesktop.WinUI.Views.Dialogs;

namespace GaiaDesktop.WinUI.Views.Pages
{
    public sealed partial class ImagesPage : Page
    {
        private const double ExpandedHeaderMinimumWidth = 1180;
        private const double WideFilterMinimumWidth = 800;
        private const double CommandLabelMinimumWidth = 900;
        private const double CompactPaddingMaximumWidth = 640;

        private readonly Dictionary<MediaPlayerElement, TypedEventHandler<MediaPlayer, MediaPlayerFailedEventArgs>> _mediaFailureHandlers = new();
        private string? _requestedMediaId;
        private MediaPlaybackDialog? _playbackDialog;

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
            await ViewModel.LoadAsync();
            if (!string.IsNullOrEmpty(_requestedMediaId)) await ViewModel.FocusItemAsync(_requestedMediaId);
        }

        private void Page_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateResponsiveLayout(e.NewSize.Width);
        }

        private void UpdateResponsiveLayout(double availableWidth)
        {
            var useExpandedHeader = availableWidth >= ExpandedHeaderMinimumWidth;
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

        private async void PlayMedia_Click(object sender, RoutedEventArgs e)
        {
            if (_playbackDialog != null || sender is not FrameworkElement { DataContext: MediaDto media }) return;
            using var dialog = new MediaPlaybackDialog(media) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
            _playbackDialog = dialog;
            try { await dialog.ShowAsync(); }
            finally { _playbackDialog = null; }
        }

        protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
        {
            base.OnNavigatingFrom(e);
            _playbackDialog?.Hide();
            ViewModel.Dispose();
        }
    }
}
