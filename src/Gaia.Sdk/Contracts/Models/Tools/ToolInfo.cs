using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Models.Tools
{
    public class ToolInfo
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("description")]
        public string Description { get; set; } = string.Empty;

        [JsonPropertyName("provider")]
        public string Provider { get; set; } = string.Empty;

        [JsonPropertyName("functions")]
        public List<FunctionToolSchema> Functions { get; set; } = [];
    }

    public class FunctionToolSchema
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("description")]
        public string Description { get; set; } = string.Empty;

        [JsonPropertyName("parameters")]
        public FunctionToolParameters Parameters { get; set; } = new();
    }

    public class FunctionToolParameters
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = "object";

        [JsonPropertyName("properties")]
        public Dictionary<string, FunctionToolParameterProperty> Properties { get; set; } = [];

        [JsonPropertyName("required")]
        public List<string> Required { get; set; } = [];
    }

    public class FunctionToolParameterProperty
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = string.Empty;

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        [JsonPropertyName("pattern")]
        public string? Pattern { get; set; }

        [JsonPropertyName("enum")]
        public List<string>? Enum { get; set; }

        [JsonPropertyName("format")]
        public string? Format { get; set; }

        [JsonPropertyName("items")]
        public FunctionToolParameterProperty? Items { get; set; }
    }
}
