using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.ConnectedDevices
{
    public interface ILocalAgentStartupTaskService
    {
        public const string LocalAgentStartupTaskId = "GaiaDesktopLocalAgentStartup";

        Task<bool> IsEnabledAsync();
        Task<bool> ReadStartupRegistrationAsync() => IsEnabledAsync();
        Task EnableAsync();
        Task DisableAsync();
    }
}
