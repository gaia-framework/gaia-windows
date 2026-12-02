using Gaia.Sdk.Contracts.Models.Chat;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Gaia.Sdk.Contracts.Dto.Chat
{
    public class DefaultChatMessageDto : IChatModelMessage
    {
        [JsonProperty("role")]
        public string Role { get; set; } = string.Empty;

        [JsonProperty("content")]
        public object? Content { get; set; }

        [JsonProperty("images", NullValueHandling = NullValueHandling.Ignore)]
        public object? Images { get; set; }
    }
}
