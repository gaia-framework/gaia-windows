using Gaia.Sdk.Contracts.Models.Integrations;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Common
{
    /// <summary>
    /// UI-agnostic interface. Implemented in the WinUI project.
    /// </summary>
    public interface IGithubInstallationsDialogService
    {
        Task<GithubAppInstallation?> PickInstallationAsync(
            IReadOnlyList<GithubAppInstallation> installations,
            ISet<string> linkedInstallationIds,
            CancellationToken cancellationToken = default);
    }
}
