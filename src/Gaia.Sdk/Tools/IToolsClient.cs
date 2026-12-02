using Gaia.Sdk.Contracts.Models.Tools;

namespace Gaia.Sdk.Tools;

public interface IToolsClient
{
    Task<ToolsResponse?> ListToolsAsync(CancellationToken cancellationToken = default);
}
