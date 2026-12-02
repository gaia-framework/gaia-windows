using Gaia.Sdk.Contracts.Models.Tools;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Tools
{
    public interface IToolService
    {
        Task<ToolsResponse?> ListToolsAsync();
        Task<int> GetToolCountAsync();
    }
}
