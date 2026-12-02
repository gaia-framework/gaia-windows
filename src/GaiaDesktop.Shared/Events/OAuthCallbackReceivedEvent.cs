using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Events
{
    public class OAuthCallbackReceivedEvent
    {
        public string? Provider { get; init; }
        public string? Status { get; init; }
    }
}
