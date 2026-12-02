using Gaia.Sdk.Contracts.Dto.Realtime;

namespace Gaia.Sdk.Realtime;

public interface IRealtimeClient
{
    Task<RealtimeProvidersResponseDto?> GetProvidersAsync(CancellationToken cancellationToken = default);

    Task<IRealtimeSession> ConnectAsync(RealtimeConnectOptions options, CancellationToken cancellationToken = default);
}
