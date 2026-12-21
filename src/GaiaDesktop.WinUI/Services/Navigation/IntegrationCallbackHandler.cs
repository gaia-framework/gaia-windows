using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Models.Integrations;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Integrations;
using System;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Services.Navigation;

internal sealed class IntegrationCallbackHandler(
    IEventAggregator events, IIntegrationsService integrations, ILoggerService logger, McpAuthorization mcp)
{
    internal async Task ProcessAsync(string url)
    {
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || mcp.Receive(uri) || !IntegrationCallback.IsIntegrationEndpoint(uri))
                return;

            if (!IntegrationCallback.HasGoogleFields(uri))
            {
                events.PublishOAuthCallbackReceived(new OAuthCallbackReceivedEvent());
                return;
            }

            var transaction = await integrations.CompleteProviderCallbackAsync(uri);

            if (transaction != null)
                events.PublishOAuthCallbackReceived(new OAuthCallbackReceivedEvent { Provider = transaction.Provider, Status = transaction.Status });
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Could not verify integration callback.");
        }
    }
}
