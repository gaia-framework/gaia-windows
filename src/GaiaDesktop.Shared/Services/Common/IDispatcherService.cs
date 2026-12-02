using System;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Common
{
    public interface IDispatcherService
    {
        Task RunOnUIThreadAsync(Action action);
    }
}
