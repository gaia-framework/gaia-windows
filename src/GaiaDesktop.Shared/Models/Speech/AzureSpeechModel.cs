using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Models.Speech
{
    public class AzureSpeechModel
    {
        [JsonProperty(nameof(Name))]
        public string Name { get; set; } = string.Empty;

        [JsonProperty(nameof(DisplayName))]
        public string DisplayName { get; set; } = string.Empty;

        [JsonProperty(nameof(LocalName))]
        public string LocalName { get; set; } = string.Empty;

        [JsonProperty(nameof(ShortName))]
        public string ShortName { get; set; } = string.Empty;

        [JsonProperty(nameof(Gender))]
        public string Gender { get; set; } = string.Empty;

        [JsonProperty(nameof(Locale))]
        public string Locale { get; set; } = string.Empty;

        [JsonProperty(nameof(LocaleName))]
        public string LocaleName { get; set; } = string.Empty;

        [JsonProperty(nameof(SampleRateHertz))]
        public string SampleRateHertz { get; set; } = string.Empty;

        [JsonProperty(nameof(VoiceType))]
        public string VoiceType { get; set; } = string.Empty;

        [JsonProperty(nameof(Status))]
        public string Status { get; set; } = string.Empty;

        [JsonProperty(nameof(WordsPerMinute))]
        public string WordsPerMinute { get; set; } = string.Empty;
    }
}
