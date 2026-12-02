using GaiaDesktop.Shared.Services.Common;
using System;

namespace GaiaDesktop.Services.WinUI.System
{
    public class WindowHandleService : IWindowHandleService
    {
        private IntPtr _windowHandle = IntPtr.Zero;

        public void SetWindowHandle(IntPtr handle)
        {
            _windowHandle = handle;
        }

        public IntPtr GetWindowHandle() => _windowHandle;
    }
}