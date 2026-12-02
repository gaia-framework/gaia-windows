#nullable enable
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Models.Notifications;

namespace GaiaDesktop.Shared.Services.Notifications
{
    public interface IWindowsPushChannelService
    {
        bool IsSupported { get; }

        Task<WindowsPushChannelInfo?> TryCreateChannelAsync(CancellationToken cancellationToken = default);
    }
}