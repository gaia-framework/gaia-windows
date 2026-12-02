using Gaia.Sdk.Contracts.Dto;
using Gaia.Sdk.Contracts.Models.Assistants;

namespace GaiaDesktop.Shared.Events
{
    /// <summary>
    /// Represents an event that is raised when an assistant is created.
    /// </summary>
    public class AssistantCreatedEvent
    {
        /// <summary>
        /// Gets or sets the created assistant.
        /// </summary>
        public Assistant Assistant { get; set; } = new();
    }
}
