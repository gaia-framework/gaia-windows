#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Models.Notifications;

namespace GaiaDesktop.Shared.Services.Notifications
{
    public interface IWindowsPushChannelService
    {
        bool IsSupported { get; }

        void Initialize();

        Task ReceiveAsync(ReadOnlyMemory<byte> payload);

        Task<WindowsPushChannelInfo?> TryCreateChannelAsync(CancellationToken cancellationToken = default);
    }
}
