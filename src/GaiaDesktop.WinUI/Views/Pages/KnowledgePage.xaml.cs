using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class KnowledgePage : Page
{
    public KnowledgePage()
    {
        InitializeComponent();
        Content = new ProjectsPage(personalKnowledge: true);
    }
}
