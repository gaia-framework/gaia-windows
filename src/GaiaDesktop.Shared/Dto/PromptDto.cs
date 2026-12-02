using GaiaDesktop.Shared.Models.Prompts;
using System;

namespace GaiaDesktop.Shared.Dto
{
    public class PromptDto
    {
        public string Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;

        public bool IsActive { get; set; }
        public PromptType PromptType { get; set; }
        public DateTime CreatedAt { get; set; }

        public PromptDto()
        { 
            Id = Guid.NewGuid().ToString();
            CreatedAt = DateTime.UtcNow;
        }

    }
}
