using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Models.Tools
{
    public class ExecuteToolResponse
    {
        [JsonPropertyName("result")]
        public object? Result { get; set; }
    }
}
