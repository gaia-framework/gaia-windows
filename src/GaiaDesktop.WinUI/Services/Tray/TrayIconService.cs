using System;
using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.ConnectedDevices;
using GaiaDesktop.Shared.Services.Notifications;
using GaiaDesktop.Shared.Services.Session;
using GaiaDesktop.Shared.Enums;
using H.NotifyIcon;
using Microsoft.UI.Xaml;

namespace GaiaDesktop.WinUI.Services.Tray
{
    public sealed class TrayIconService : ITrayIconService
    {
        private readonly ILocalAgentProcessService _localAgentProcessService;
        private readonly IUserSessionService _userSessionService;
        private readonly INotificationService _notificationService;
        private readonly INavigationService _navigationService;
        private readonly IWindowManagerService _windowManagerService;
        private readonly ILoggerService _loggerService;

        private Window? _window;
        private TaskbarIcon? _taskbarIcon;
        private bool _isDisposed;

        public TrayIconService(
            ILocalAgentProcessService localAgentProcessService,
            IUserSessionService userSessionService,
            INotificationService notificationService,
            INavigationService navigationService,
            IWindowManagerService windowManagerService,
            ILoggerService loggerService)
        {
            _localAgentProcessService = localAgentProcessService;
            _userSessionService = userSessionService;
            _notificationService = notificationService;
            _navigationService = navigationService;
            _windowManagerService = windowManagerService;
            _loggerService = loggerService;
        }

        public bool IsQuitRequested { get; private set; }

        public void Initialize(Window window, TaskbarIcon taskbarIcon)
        {
            _window = window ?? throw new ArgumentNullException(nameof(window));
            _taskbarIcon = taskbarIcon ?? throw new ArgumentNullException(nameof(taskbarIcon));
            _taskbarIcon.ForceCreate();
        }

        public void ShowMainWindow()
        {
            if (_window == null)
            {
                return;
            }

            _window.Show(disableEfficiencyMode: true);
            _userSessionService.SetWindowVisible(true);

            try
            {
                _windowManagerService.BringToForeground();
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Could not bring GAIA Desktop to the foreground: {ex.Message}");
            }
        }

        public void HideMainWindowToTray()
        {
            _userSessionService.SetWindowActive(false);
            _userSessionService.SetWindowVisible(false);
            _window?.Hide(enableEfficiencyMode: true);
        }

        public void OpenConnectedDevices()
        {
            ShowMainWindow();
            _navigationService.NavigateTo(NavigationPageKeys.ConnectedDevicesPage);
        }

        public async Task QuitAsync()
        {
            if (IsQuitRequested)
            {
                return;
            }

            IsQuitRequested = true;

            try
            {
                await _localAgentProcessService.StopAsync();
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Failed to stop Local Agent during tray quit: {ex.Message}");
            }

            try
            {
                await _userSessionService.StopAsync();
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Failed to stop user session during tray quit: {ex.Message}");
            }

            _notificationService.Reset();
            Dispose();
            _window?.Close();
            App.Current.Exit();
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _taskbarIcon?.Dispose();
            _taskbarIcon = null;
        }
    }
}
