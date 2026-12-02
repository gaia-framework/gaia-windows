using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Models.Tools;

namespace Gaia.Sdk.Tools;

public sealed class ToolsClient : GaiaApiClient, IToolsClient
{
    public ToolsClient(
        HttpClient httpClient,
        IGaiaEndpointProvider endpointProvider,
        IGaiaTokenProvider tokenProvider,
        IGaiaAuthRefreshHandler refreshHandler)
        : base(httpClient, endpointProvider, tokenProvider, refreshHandler)
    {
    }

    public Task<ToolsResponse?> ListToolsAsync(CancellationToken cancellationToken = default)
    {
        return GetJsonOrDefaultAsync<ToolsResponse>("/tools", cancellationToken);
    }
}
