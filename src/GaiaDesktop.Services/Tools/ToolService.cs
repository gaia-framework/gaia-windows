using Gaia.Sdk.Tools;
using Gaia.Sdk.Contracts.Models.Tools;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Tools;

namespace GaiaDesktop.Services.Tools
{
    public class ToolService : IToolService
    {
        private readonly IToolsClient _toolsClient;
        private readonly ILoggerService _loggerService;

        public ToolService(IToolsClient toolsClient, ILoggerService loggerService)
        {
            _toolsClient = toolsClient;
            _loggerService = loggerService;
        }

        /// <summary>
        /// Fetches the list of available tools.
        /// </summary>
        public async Task<ToolsResponse?> ListToolsAsync()
        {
            try
            {
                return await _toolsClient.ListToolsAsync();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to list tools from GAIA API.");
                return null;
            }
        }

        /// <summary>
        /// Fetches the total count of tools by calling ListToolsAsync.
        /// </summary>
        public async Task<int> GetToolCountAsync()
        {
            var toolsResponse = await ListToolsAsync();
            return toolsResponse?.TotalResults ?? 0;
        }
    }
}
