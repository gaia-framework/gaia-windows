using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Models.Integrations;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Integrations;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using System;
using Windows.ApplicationModel.Activation;

namespace GaiaDesktop.WinUI.Services.Navigation
{
    public class DeepLinkService : IDeepLinkService
    {
        private readonly IntegrationCallbackHandler _callbacks;

        public DeepLinkService(
            IEventAggregator eventAggregator, IIntegrationsService integrationsService, ILoggerService logger, McpAuthorization mcp)
        {
            _callbacks = new(eventAggregator, integrationsService, logger, mcp);
        }

        public void HandleActivation(object activationArgs, object window)
        {
            if (window is not Window)
                throw new ArgumentException("Invalid window instance passed to DeepLinkService");

            // App SDK activation can expose the protocol interface without the concrete WinRT class.
            var protocol = activationArgs switch
            {
                IProtocolActivatedEventArgs direct => direct,
                AppActivationArguments { Kind: ExtendedActivationKind.Protocol, Data: IProtocolActivatedEventArgs forwarded } => forwarded,
                _ => null
            };

            // Keep window activation independent of the provider lookup. The handler observes failures.
            if (protocol != null)
                _ = _callbacks.ProcessAsync(protocol.Uri.ToString());
        }
    }
}
