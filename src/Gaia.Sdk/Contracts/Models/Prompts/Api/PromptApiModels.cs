using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Models.Prompts.Api
{
    public sealed class PromptContentPiece
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = "";

        [JsonPropertyName("text")]
        public string? Text { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        public static PromptContentPiece TextPiece(string text) =>
            new() { Type = "text", Text = text };

        public static PromptContentPiece VariablePiece(string name) =>
            new() { Type = "input_variable", Name = name };
    }

    public sealed class ApiPrompt
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = "";

        [JsonPropertyName("userId")]
        public string UserId { get; set; } = "";

        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        [JsonPropertyName("content")]
        public List<PromptContentPiece> Content { get; set; } = new();

        [JsonPropertyName("createdAt")]
        public DateTimeOffset CreatedAt { get; set; }

        [JsonPropertyName("updatedAt")]
        public DateTimeOffset UpdatedAt { get; set; }
    }

    public sealed class PromptsListResponse
    {
        [JsonPropertyName("prompts")]
        public List<ApiPrompt> Prompts { get; set; } = new();
    }

    public sealed class PromptResponse
    {
        [JsonPropertyName("prompt")]
        public ApiPrompt Prompt { get; set; } = new();
    }

    public sealed class CreatePromptRequest
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        [JsonPropertyName("content")]
        public List<PromptContentPiece> Content { get; set; } = new();
    }

    public sealed class UpdatePromptRequest
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        [JsonPropertyName("content")]
        public List<PromptContentPiece>? Content { get; set; }
    }

    /// <summary>
    /// UI-neutral result object
    /// Dialogs produce this, services consume it.
    /// </summary>
    public sealed class PromptUpsertDraft
    {
        public string Name { get; init; } = "";
        public string? Description { get; init; }
        /// <summary>Human readable template (with {{var}}) used by the editor.</summary>
        public string Template { get; init; } = "";

        /// <summary>Backend payload</summary>
        public IReadOnlyList<PromptContentPiece> Content { get; init; } = Array.Empty<PromptContentPiece>();

        /// <summary>Extracted variable names</summary>
        public IReadOnlyList<string> Variables { get; init; } = Array.Empty<string>();
    }
}
