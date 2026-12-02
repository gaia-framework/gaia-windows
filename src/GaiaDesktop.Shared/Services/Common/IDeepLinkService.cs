using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Common
{
    public interface IDeepLinkService
    {
        void HandleActivation(object activationArgs, object window);
    }
}
