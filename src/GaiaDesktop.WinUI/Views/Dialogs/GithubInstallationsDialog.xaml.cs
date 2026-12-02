using Gaia.Sdk.Contracts.Models.Integrations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace GaiaDesktop.WinUI.Views.Dialogs
{
    public sealed partial class GithubInstallationsDialog : ContentDialog
    {
        public ObservableCollection<GithubInstallationDisplayItem> Items { get; } = new();

        public GithubAppInstallation? SelectedInstallation { get; private set; }

        public GithubInstallationsDialog(
            IEnumerable<GithubAppInstallation> installations,
            ISet<string> linkedInstallationIds)
        {
            InitializeComponent();

            var list = installations?.ToList() ?? new List<GithubAppInstallation>();
            if (list.Count == 0)
            {
                NoInstallationsText.Visibility = Visibility.Visible;
                return;
            }

            foreach (var inst in list)
            {
                var id = inst.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var linked = linkedInstallationIds.Contains(id);
                Items.Add(new GithubInstallationDisplayItem(inst, linked));
            }

            NoInstallationsText.Visibility = Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void LinkButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is GithubInstallationDisplayItem item)
            {
                SelectedInstallation = item.Installation;
                Hide();
            }
        }
    }
}
