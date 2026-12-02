using System;
using System.Threading.Tasks;
using H.NotifyIcon;
using Microsoft.UI.Xaml;

namespace GaiaDesktop.WinUI.Services.Tray
{
    public interface ITrayIconService : IDisposable
    {
        bool IsQuitRequested { get; }

        void Initialize(Window window, TaskbarIcon taskbarIcon);
        void ShowMainWindow();
        void HideMainWindowToTray();
        void OpenConnectedDevices();
        Task QuitAsync();
    }
}
