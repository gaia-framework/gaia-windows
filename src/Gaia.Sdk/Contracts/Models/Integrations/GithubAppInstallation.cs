using System.Collections.Generic;

namespace Gaia.Sdk.Contracts.Models.Integrations
{
    public sealed class GithubAppInstallation
    {
        public long Id { get; set; }

        public string? AccountLogin { get; set; }

        public string? AccountType { get; set; }
    }

    public sealed class GithubAppInstallationsResponse
    {
        public List<GithubAppInstallation> Installations { get; set; } = new();
    }
}
