using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Voice;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using System;
using System.ComponentModel;
using System.Threading.Tasks;
using Windows.Graphics;
using WinRT.Interop;
using GaiaDesktop.WinUI.Views.Companion;

namespace GaiaDesktop.WinUI.Services.Voice
{
    public class VoiceCompanionWindowService : IVoiceCompanionWindowService
    {
        private readonly IDispatcherService _dispatcherService;
        private readonly IEventAggregator _eventAggregator;
        private readonly INavigationService _navigationService;
        private readonly IVoiceSessionManager _voiceSessionManager;
        private readonly IWindowManagerService _windowManagerService;
        private VoiceCompanionWindow? _window;
        private bool _hasPositionedWindow;

        public VoiceCompanionWindowService(
            IDispatcherService dispatcherService,
            IEventAggregator eventAggregator,
            IVoiceSessionManager voiceSessionManager,
            INavigationService navigationService,
            IWindowManagerService windowManagerService)
        {
            _dispatcherService = dispatcherService;
            _eventAggregator = eventAggregator;
            _voiceSessionManager = voiceSessionManager;
            _navigationService = navigationService;
            _windowManagerService = windowManagerService;

            _eventAggregator.LogoutRequested += EventAggregator_LogoutRequested;
            _voiceSessionManager.PropertyChanged += VoiceSessionManager_PropertyChanged;
        }

        public bool IsOpen => _window != null;

        public Task ShowAsync()
            => _dispatcherService.RunOnUIThreadAsync(ShowInternal);

        public Task CloseAsync()
            => _dispatcherService.RunOnUIThreadAsync(CloseInternal);

        private void ShowInternal()
        {
            if (_window == null)
            {
                _window = new VoiceCompanionWindow(_voiceSessionManager, OpenFullVoicePage);
                _window.Closed += Window_Closed;
            }

            _window.Activate();
            ConfigureWindow(_window);
        }

        private void CloseInternal()
        {
            if (_window == null)
            {
                return;
            }

            var window = _window;
            _window = null;
            _hasPositionedWindow = false;
            window.Closed -= Window_Closed;
            window.Close();
        }

        private void ConfigureWindow(Microsoft.UI.Xaml.Window window)
        {
            var handle = WindowNative.GetWindowHandle(window);
            if (handle == IntPtr.Zero)
            {
                return;
            }

            var windowId = Win32Interop.GetWindowIdFromWindow(handle);
            var appWindow = AppWindow.GetFromWindowId(windowId);
            if (appWindow == null)
            {
                return;
            }

            appWindow.Title = "GAIA Voice Companion";

            if (appWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsResizable = true;
                presenter.IsMaximizable = false;
                presenter.IsMinimizable = true;
            }

            if (_hasPositionedWindow)
            {
                return;
            }

            var size = new SizeInt32(420, 560);
            appWindow.Resize(size);

            var displayArea = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary);
            var x = Math.Max(displayArea.WorkArea.X, displayArea.WorkArea.X + displayArea.WorkArea.Width - size.Width - 24);
            var y = Math.Max(displayArea.WorkArea.Y, displayArea.WorkArea.Y + 48);
            appWindow.Move(new PointInt32(x, y));

            _hasPositionedWindow = true;
        }

        private void Window_Closed(object sender, Microsoft.UI.Xaml.WindowEventArgs args)
        {
            if (_window != null)
            {
                _window.Closed -= Window_Closed;
                _window = null;
                _hasPositionedWindow = false;
            }
        }

        private void OpenFullVoicePage()
        {
            _windowManagerService.BringToForeground();
            _navigationService.NavigateTo(NavigationPageKeys.VoiceChatPage);
        }

        private void EventAggregator_LogoutRequested(object? sender, LogoutRequestedEvent e)
        {
            _ = CloseAsync();
        }

        private void VoiceSessionManager_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(IVoiceSessionManager.BackgroundModeEnabled)
                && !_voiceSessionManager.BackgroundModeEnabled
                && IsOpen)
            {
                _ = CloseAsync();
            }
        }
    }
}