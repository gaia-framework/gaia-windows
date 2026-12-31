using System;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.ConnectedDevices;

internal static class DeviceTransfer
{
    // Keep identity, history and permissions in place. Only transfer the existing
    // Assistant startup choice after the tray has proved its identity and health.
    internal static async Task<bool> SwitchAsync(ILocalAgentStartupTaskService startup,
        Func<Task<bool>> verify, Func<bool> enabled, Action<bool> save)
    {
        bool requested = enabled();
        if (!await verify() || enabled() != requested) return false;
        if (!requested) return true;

        // Do not turn a disabled OS task on during recovery, even if the saved
        // app preference is stale. A concurrent change to the toggle wins.
        bool wasActive = await startup.ReadStartupRegistrationAsync();
        if (!enabled()) return false;
        bool committed = false;
        bool saving = false;
        try
        {
            if (wasActive)
            {
                await startup.DisableAsync();
                if (await startup.ReadStartupRegistrationAsync()) return false;
            }
            if (!await verify() || !enabled()) return false;
            saving = true;
            save(false);
            committed = true;
            return true;
        }
        finally
        {
            if (!committed) await RestoreAsync(startup, enabled, save, wasActive, saving);
        }
    }

    private static async Task RestoreAsync(ILocalAgentStartupTaskService startup, Func<bool> enabled,
        Action<bool> save, bool wasActive, bool saving)
    {
        if (wasActive && !await startup.ReadStartupRegistrationAsync() && (saving || enabled()))
            await startup.EnableAsync();

        if (saving && !enabled()) save(true);
    }
}
