using GaiaDesktop.Shared.ViewModels.Subagents;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class AgentTeamsPage : Page
{
    public AgentTeamsPage()
    {
        InitializeComponent();
        DataContext = new AgentTeamSettingsViewModel();
    }
}
