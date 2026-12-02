using System;

namespace GaiaDesktop.Shared.Services.Common
{
    public interface IWindowHandleService
    {
        IntPtr GetWindowHandle();
        void SetWindowHandle(IntPtr handle);
    }
}
