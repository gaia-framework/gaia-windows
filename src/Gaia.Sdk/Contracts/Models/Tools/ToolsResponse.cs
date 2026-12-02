using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace Gaia.Sdk.Contracts.Models.Tools
{
    public class ToolsResponse
    {
        [JsonPropertyName("tools")]
        public List<ToolInfo> Tools { get; set; } = [];

        [JsonPropertyName("totalResults")]
        public int TotalResults { get; set; }
    }
}
