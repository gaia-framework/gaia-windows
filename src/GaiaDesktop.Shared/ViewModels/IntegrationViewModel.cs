using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.Generic;
using System.Windows.Input;

namespace GaiaDesktop.Shared.ViewModels
{
    public class IntegrationViewModel : ObservableObject
    {
        public string Provider { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string AccountUsername { get; set; } = string.Empty;
        public string ConnectedAt { get; set; } = string.Empty;
        public string[] Scopes { get; set; } = [];
        public string AccountId { get; set; } = string.Empty;
        public bool IsPrimary { get; set; }


        public string ScopesString => Scopes != null ? string.Join(", ", Scopes) : "";
        public string Status => IsConnected ? "Connected" : "Not Connected";
        public string StatusColorName => IsConnected ? "LimeGreen" : "Gray";
        public string ActionLabel => IsConnected ? "Disconnect" : "Connect";
        public ICommand? ActionCommand { get; set; }
        public bool IsConnected { get; set; }
    }
}
