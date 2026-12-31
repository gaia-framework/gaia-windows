using System;
using System.Threading.Tasks;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Services.ConnectedDevices;
using Gaia.Sdk.Code;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public sealed partial class SettingsPageViewModel
{
    public Task<(Uri Endpoint, Guid Device)?> GetTransferDeviceAsync()
        => _localAgentProcessService.GetTransferDeviceAsync(false);

    public async Task<bool> CompleteTransferAsync(Uri endpoint, Guid device, int processId)
    {
        if (!OperatingSystem.IsWindows()) return false;

        async Task<bool> VerifyAsync()
        {
            // The device list may take time. Check the live tray *after* that request
            // so a disconnect while the request was in flight cannot switch startup.
            return await _localAgentProcessService.GetTransferDeviceAsync(true) == (endpoint, device)
                && OperatingSystem.IsWindows()
                && await WindowsAgentStatus.CheckDeviceAsync(processId, endpoint, device) == WindowsAgentState.Connected
                && WindowsAgentStatus.IsReserved(endpoint, device);
        }

        bool switched = await DeviceTransfer.SwitchAsync(_localAgentStartupTaskService, VerifyAsync,
            () => LocalAgentStartAtWindowsLogin,
            value => _userSettingsService.Set(UserSettings.LocalAgentStartAtWindowsLogin, value));
        if (switched) OnPropertyChanged(nameof(LocalAgentStartAtWindowsLogin));
        return switched;
    }
}
