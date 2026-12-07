using System.Collections.Generic;

using System.Globalization;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Models.Integrations
{
    public sealed class GithubAppInstallation
    {
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public long Id { get; set; }

        [JsonPropertyName("installationId")]
        public string? LegacyInstallationId
        {
            set
            {
                if (Id == 0 && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) Id = id;
            }
        }

        public string? AccountLogin { get; set; }

        public string? AccountType { get; set; }
    }

    public sealed record GithubAppRepository(string Id, string FullName);

    public sealed record GithubAppRepositoriesResponse(IReadOnlyList<GithubAppRepository> Repositories);

    public sealed class GithubAppInstallationsResponse
    {
        public List<GithubAppInstallation> Installations { get; set; } = new();
    }
}
