using GaiaDesktop.Shared.Models.Prompts;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Prompts
{
    public interface IDefaultPromptResolver
    {
        string? ConfiguredPromptId { get; }

        IReadOnlyDictionary<string, string> GetConfiguredVariables();

        void SaveConfiguration(string promptId, IReadOnlyDictionary<string, string> variables);

        void ClearConfiguration();

        Task<DefaultPromptResolution> ResolveAsync();
    }
}
