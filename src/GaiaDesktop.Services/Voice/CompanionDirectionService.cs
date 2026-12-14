using Gaia.Sdk.Core;
using GaiaDesktop.Shared.ViewModels.Companion;

namespace GaiaDesktop.Services.Voice;

// The native client owns authentication. The embedded scene receives only validated presentation fields.
public sealed class CompanionDirectionService(HttpClient http, IGaiaEndpointProvider endpoint, IGaiaTokenProvider tokens,
    IGaiaAuthRefreshHandler refresh) : GaiaApiClient(http, endpoint, tokens, refresh), ICompanionDirectionService
{
    public Task<CompanionDirection> DecideAsync(bool voice, string id, object request, CancellationToken cancellationToken)
    {
        var key = Uri.EscapeDataString(id);
        var route = voice ? $"/voice/sessions/{key}/companion-direction" : $"/runs/{key}/companion/decisions";

        return SendJsonAsync<CompanionDirection>(HttpMethod.Post, route, request, cancellationToken);
    }
}
