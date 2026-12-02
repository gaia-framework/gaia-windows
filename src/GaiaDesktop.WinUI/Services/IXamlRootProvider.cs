using Microsoft.UI.Xaml;

namespace GaiaDesktop.Services.WinUI.Dialogs
{
    public interface IXamlRootProvider
    {
        XamlRoot? XamlRoot { get; set; }
    }
}
