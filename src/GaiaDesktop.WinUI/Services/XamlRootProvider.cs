using Microsoft.UI.Xaml;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GaiaDesktop.Services.WinUI.Dialogs
{
    public sealed class XamlRootProvider : IXamlRootProvider
    {
        public XamlRoot? XamlRoot { get; set; }
    }
}
