using System.Collections.Generic;

namespace Gaia.Sdk.Contracts.Models.Assistants
{
    public sealed record GetAssistantResponse(Assistant Assistant);

    public class GetAssistantsResponse
    {
        public List<Assistant> Assistants { get; set; } = [];
    }
}
