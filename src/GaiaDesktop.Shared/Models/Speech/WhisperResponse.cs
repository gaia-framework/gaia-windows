using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace GaiaDesktop.Shared.Models.Speech
{
    public class WhisperResponse
    {
        [JsonProperty("text")]
        public string Text { get; set; } = string.Empty;
    }
}
