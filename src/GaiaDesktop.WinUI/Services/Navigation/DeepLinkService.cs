using GaiaDesktop.Shared.Services.Authentication;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Events;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using System;
using Windows.ApplicationModel.Activation;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Models.Integrations;
using GaiaDesktop.Shared.Services.Integrations;

namespace GaiaDesktop.WinUI.Services.Navigation
{
    public class DeepLinkService : IDeepLinkService
    {
        private readonly IEventAggregator _eventAggregator;
        private readonly IIntegrationsService _integrationsService;
        private readonly McpAuthorization _mcp;
        private readonly ILoggerService _logger;

        public DeepLinkService(
            IEventAggregator eventAggregator, IIntegrationsService integrationsService, ILoggerService logger, McpAuthorization mcp
            )
        {
            _eventAggregator = eventAggregator;
            _integrationsService = integrationsService;
            _mcp = mcp;
            _logger = logger;
        }

        public void HandleActivation(object activationArgs, object window)
        {
            if (window is not Window mainWindow)
                throw new ArgumentException("Invalid window instance passed to DeepLinkService");

            if (activationArgs is ProtocolActivatedEventArgs protocolArgs)
            {
                ProcessDeepLink(protocolArgs.Uri.ToString(), mainWindow);
            }
            else if (activationArgs is AppActivationArguments appArgs &&
                     appArgs.Kind == ExtendedActivationKind.Protocol &&
                     appArgs.Data is ProtocolActivatedEventArgs protocolData)
            {
                ProcessDeepLink(protocolData.Uri.ToString(), mainWindow);
            }
        }

        private async void ProcessDeepLink(string url, Window mainWindow)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || _mcp.Receive(uri) || !IntegrationCallback.IsIntegrationEndpoint(uri))
                return;

            try
            {
                if (IntegrationCallback.HasGoogleFields(uri))
                {
                    var transaction = await _integrationsService.CompleteProviderCallbackAsync(uri);

                    if (transaction == null)
                        return;

                    _eventAggregator.PublishOAuthCallbackReceived(new OAuthCallbackReceivedEvent { Provider = transaction.Provider, Status = transaction.Status });

                    return;
                }

                _eventAggregator.PublishOAuthCallbackReceived(new OAuthCallbackReceivedEvent());
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Could not verify integration callback.");
            }
        }

    }
}
