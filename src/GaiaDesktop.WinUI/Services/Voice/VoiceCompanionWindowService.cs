using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Voice;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.ComponentModel;
using System.Threading.Tasks;
using Windows.Graphics;
using WinRT.Interop;
using GaiaDesktop.WinUI.Views.Companion;
using GaiaDesktop.WinUI.Views.Pages;

namespace GaiaDesktop.WinUI.Services.Voice
{
    public class VoiceCompanionWindowService : IVoiceCompanionWindowService
    {
        private readonly IDispatcherService _dispatcherService;
        private readonly IEventAggregator _eventAggregator;
        private readonly INavigationService _navigationService;
        private readonly IVoiceSessionManager _voiceSessionManager;
        private readonly IWindowManagerService _windowManagerService;
        private readonly VoiceCompanionWindowState _state = new();
        private VoiceCompanionWindow? _window;
        private Window? _main;
        private bool _mainInFront;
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
        public bool IsVisible => _state.IsVisible;

        public event Action? VisibilityChanged
        {
            add => _state.VisibilityChanged += value;
            remove => _state.VisibilityChanged -= value;
        }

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
                _window.Activated += Window_Activated;
                _window.AppWindow.Changed += Window_Changed;
                _main = App.MainWindow;
                if (_main != null)
                {
                    _main.Activated += Window_Activated;
                    _main.AppWindow.Changed += Window_Changed;
                }
            }

            _mainInFront = false;
            if (_window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
                presenter.Restore();

            _window.Activate();
            ConfigureWindow(_window);
            UpdateVisibility();
        }

        private void CloseInternal()
        {
            if (_window == null)
            {
                return;
            }

            var window = _window;
            Detach(window);
            window.Close();
        }

        private void Detach(VoiceCompanionWindow window)
        {
            window.Closed -= Window_Closed;
            window.Activated -= Window_Activated;
            window.AppWindow.Changed -= Window_Changed;
            if (_main != null)
            {
                _main.Activated -= Window_Activated;
                _main.AppWindow.Changed -= Window_Changed;
                _main = null;
            }

            _window = null;
            _hasPositionedWindow = false;
            _state.Update(false, false, false);
        }

        private void Window_Activated(object sender, WindowActivatedEventArgs args)
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated) return;

            _mainInFront = ReferenceEquals(sender, _main);
            UpdateVisibility();
        }

        private void Window_Changed(AppWindow sender, AppWindowChangedEventArgs args) => UpdateVisibility();

        private void UpdateVisibility()
        {
            if (_window == null) return;

            var popup = _window.AppWindow;
            var minimized = popup.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };
            // Activation alone must not steal the avatar from a side-by-side
            // window. Only a maximized main window on this display covers it.
            var covered = _mainInFront && _main?.AppWindow is { IsVisible: true } main &&
                main.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized } &&
                DisplayArea.GetFromWindowId(main.Id, DisplayAreaFallback.Nearest).DisplayId.Equals(
                    DisplayArea.GetFromWindowId(popup.Id, DisplayAreaFallback.Nearest).DisplayId);
            _state.Update(popup.IsVisible, minimized, covered);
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
            if (_window != null && ReferenceEquals(sender, _window))
                Detach(_window);
        }

        private void OpenFullVoicePage()
        {
            _windowManagerService.BringToForeground();
            // Navigating to an already active page invokes OnNavigatedFrom,
            // which intentionally ends a page-only call.
            if (_navigationService.MainFrame is not Frame { Content: VoiceChatPage })
                _navigationService.NavigateTo(NavigationPageKeys.VoiceChatPage);

            CloseInternal();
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
