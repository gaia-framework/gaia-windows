using GaiaDesktop.WinUI.Views.Pages;
using Microsoft.UI.Xaml;
using GaiaDesktop.Services.WinUI.Authentication;
using Microsoft.Extensions.DependencyInjection;
using GaiaDesktop.Shared.Services.Authentication;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Events;
using System;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Services.Notifications;
using GaiaDesktop.Shared.Services.Session;
using GaiaDesktop.Shared.Services.ConnectedDevices;
using GaiaDesktop.WinUI.Services.Tray;
using GaiaDesktop.WinUI.ViewModels;
using H.NotifyIcon;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using WinRT.Interop;

namespace GaiaDesktop.WinUI
{
    public sealed partial class MainWindow : Window
    {
        private readonly ITokenStorageService _tokenStorageService;
        private readonly INavigationService _navigationService;
        private readonly IEventAggregator _eventAggregator;
        private readonly IUserSessionService _userSessionService;
        private readonly INotificationService _notificationService;
        private readonly ILocalAgentProcessService _localAgentProcessService;
        private readonly ITrayIconService _trayIconService;
        private readonly AppWindow _appWindow;
        private bool _handlersDetached;

        public TrayIconViewModel TrayViewModel { get; }

        public MainWindow()
        {
            TrayViewModel = App.Current.ServiceHost.Services.GetRequiredService<TrayIconViewModel>();
            this.InitializeComponent();
            App.Current.ServiceHost.Services.GetRequiredService<Services.Voice.VoiceRoomAudioFactory>().Attach(WindowRoot);
            _tokenStorageService = App.Current.ServiceHost.Services.GetRequiredService<ITokenStorageService>();
            _navigationService = App.Current.ServiceHost.Services.GetRequiredService<INavigationService>();
            _navigationService.MainFrame = RootFrame;
            _eventAggregator = App.Current.ServiceHost.Services.GetRequiredService<IEventAggregator>();
            _userSessionService = App.Current.ServiceHost.Services.GetRequiredService<IUserSessionService>();
            _notificationService = App.Current.ServiceHost.Services.GetRequiredService<INotificationService>();
            _localAgentProcessService = App.Current.ServiceHost.Services.GetRequiredService<ILocalAgentProcessService>();
            _trayIconService = App.Current.ServiceHost.Services.GetRequiredService<ITrayIconService>();
            _trayIconService.Initialize(this, GaiaTrayIcon);
            _eventAggregator.LogoutRequested += EventAggregator_PublishLogoutRequested;

            var windowId = Win32Interop.GetWindowIdFromWindow(WindowNative.GetWindowHandle(this));
            _appWindow = AppWindow.GetFromWindowId(windowId);
            Activated += MainWindow_Activated;
            Closed += MainWindow_Closed;
            _appWindow.Closing += AppWindow_Closing;
            _appWindow.Changed += AppWindow_Changed;
            UpdateWindowVisibility();
        }

        private async void EventAggregator_PublishLogoutRequested(object? sender, LogoutRequestedEvent @event)
        {
            await _localAgentProcessService.StopAsync();
            await _userSessionService.StopAsync();
            _notificationService.Reset();
            _navigationService.MainFrame = RootFrame;
            NavigateToInitialPage();
        }

        private async void MainWindow_Closed(object sender, WindowEventArgs args)
        {
            try
            {
                if (!_trayIconService.IsQuitRequested)
                {
                    await _localAgentProcessService.StopAsync();
                }
            }
            finally
            {
                DetachWindowHandlers();
                TrayViewModel.Dispose();
                _trayIconService.Dispose();
                App.Current.Dispose();
            }
        }

        private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
        {
            if (_trayIconService.IsQuitRequested)
            {
                return;
            }

            args.Cancel = true;
            _trayIconService.HideMainWindowToTray();
        }

        private void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
        {
            var isActive = args.WindowActivationState != WindowActivationState.Deactivated;
            _userSessionService.SetWindowActive(isActive);
            UpdateWindowVisibility();

            if (isActive)
            {
                _userSessionService.ReportInteraction();
            }
        }

        private void AppWindow_Changed(AppWindow sender, AppWindowChangedEventArgs args)
        {
            UpdateWindowVisibility();
        }

        private void UpdateWindowVisibility()
        {
            var isVisible = true;

            if (_appWindow.Presenter is OverlappedPresenter presenter)
            {
                isVisible = presenter.State != OverlappedPresenterState.Minimized;
            }

            _userSessionService.SetWindowVisible(isVisible);
        }

        private void DetachWindowHandlers()
        {
            if (_handlersDetached)
            {
                return;
            }

            _handlersDetached = true;
            _eventAggregator.LogoutRequested -= EventAggregator_PublishLogoutRequested;
            Activated -= MainWindow_Activated;
            Closed -= MainWindow_Closed;
            _appWindow.Closing -= AppWindow_Closing;
            _appWindow.Changed -= AppWindow_Changed;
        }

        public void NavigateToInitialPage()
        {
            var isTokenExpired = _tokenStorageService.IsTokenExpired();
            var isCloseToExpiry = _tokenStorageService.IsCloseToExpiry();

            if (isTokenExpired || isCloseToExpiry)
            {
                // Token is expired or not found → Show login page
                _navigationService.NavigateTo(typeof(LoginPage));
            }
            else
            {
                // Token is valid → Navigate to ShellPage
                _navigationService.NavigateTo(typeof(ShellPage));
            }
        }

        public void NavigateToShell()
        {
            RootFrame.Navigate(typeof(ShellPage));
        }
    }
}
