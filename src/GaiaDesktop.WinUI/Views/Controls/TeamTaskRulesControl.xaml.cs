using GaiaDesktop.Shared.ViewModels.Subagents;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Controls;

public sealed partial class TeamTaskRulesControl : UserControl
{
    public TeamTaskRulesControl()
    {
        InitializeComponent();
    }

    private void RemoveField_Click(object sender, RoutedEventArgs args)
    {
        if (DataContext is TeamTaskRules rules && sender is Button { DataContext: TeamResultField field })
            rules.RemoveFieldCommand.Execute(field);
    }
}
