using GaiaDesktop.Shared.Services.Common;
using System;
using System.Threading.Tasks;
using Windows.System;

namespace GaiaDesktop.Services.WinUI.System
{
    public class UriLauncherService : IUriLauncherService
    {
        public async Task LaunchUriAsync(string uri)
        {
            await Launcher.LaunchUriAsync(new Uri(uri));
        }
    }
}
