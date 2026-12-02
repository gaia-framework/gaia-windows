using System;
using System.Collections.Generic;

namespace GaiaDesktop.Shared.Models.Prompts
{
    public enum DefaultPromptResolutionStatus
    {
        None,
        Resolved,
        MissingVariables,
        Deleted,
        Unavailable,
    }

    public sealed record DefaultPromptResolution
    {
        public DefaultPromptResolution(
            DefaultPromptResolutionStatus status,
            string? instructions = null,
            string? promptName = null,
            IReadOnlyList<string>? missingVariables = null)
        {
            Status = status;
            Instructions = instructions;
            PromptName = promptName;
            MissingVariables = missingVariables ?? Array.Empty<string>();
        }

        public DefaultPromptResolutionStatus Status { get; }
        public string? Instructions { get; }
        public string? PromptName { get; }
        public IReadOnlyList<string> MissingVariables { get; }
    }
}
