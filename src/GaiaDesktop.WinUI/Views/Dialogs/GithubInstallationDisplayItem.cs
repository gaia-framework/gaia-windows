using Gaia.Sdk.Contracts.Models.Integrations;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Dialogs
{
    public sealed class GithubInstallationDisplayItem
    {
        public GithubInstallationDisplayItem(GithubAppInstallation installation, bool isLinked)
        {
            Installation = installation;
            IsLinked = isLinked;
        }

        public GithubAppInstallation Installation { get; }

        public string InstallationId => Installation.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);

        public string AccountLogin => Installation.AccountLogin ?? "Unknown";

        public string AccountType => Installation.AccountType ?? "Unknown";

        public bool IsLinked { get; }
    }
}
