using Microsoft.UI.Xaml;
using Microsoft.UI;
using System;
using WinRT.Interop;
using Microsoft.UI.Windowing;

namespace GaiaDesktop.WinUI.Helpers
{
    public static class TitleBarHelper
    {
        public static void ExpandViewIntoTitleBar(Window window, FrameworkElement titleBar)
        {
            IntPtr hwnd = WindowNative.GetWindowHandle(window);
            var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = AppWindow.GetFromWindowId(windowId);

            if (appWindow != null)
            {
                appWindow.TitleBar.ExtendsContentIntoTitleBar = true;
            }

            // Set the drag regions for the custom title bar (if needed)
            window.SetTitleBar(titleBar);
        }

        public static void SetupTitleBar(Window window)
        {
            IntPtr hwnd = WindowNative.GetWindowHandle(window);
            var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = AppWindow.GetFromWindowId(windowId);

            if (appWindow != null)
            {
                var titleBar = appWindow.TitleBar;

                // Let Windows choose foreground and interaction colors for the active theme.
                titleBar.ForegroundColor = null;
                titleBar.BackgroundColor = Microsoft.UI.Colors.Transparent;
                titleBar.ButtonForegroundColor = null;
                titleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
                titleBar.ButtonHoverForegroundColor = null;
                titleBar.ButtonHoverBackgroundColor = null;
                titleBar.ButtonPressedForegroundColor = null;
                titleBar.ButtonPressedBackgroundColor = null;

                // Inactive window colors
                titleBar.InactiveForegroundColor = null;
                titleBar.InactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
                titleBar.ButtonInactiveForegroundColor = null;
                titleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
            }
        }
    }
}
