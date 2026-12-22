using Gaia.Sdk.Core;

namespace GaiaDesktop.Services.Chat;

// A 401 can arrive after sign-out. Cancel the SDK's pending request and its
// refresh/retry on account changes, while allowing the same account to refresh.
internal sealed class AnswerRequestScope(IGaiaEndpointProvider endpoint, IGaiaTokenProvider tokens)
{
    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> send, CancellationToken cancellationToken = default)
    {
        if (tokens is not IGaiaAuthorizationNotifications auth)
            throw new InvalidOperationException("Interactive answers require a signed-in session.");

        var generation = auth.AuthorizationGeneration;
        var server = endpoint.ApiBaseUrl;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        void CheckOwner()
        {
            if (generation == auth.AuthorizationGeneration && server == endpoint.ApiBaseUrl) return;

            try
            {
                request.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The account service may have captured this callback before unsubscription.
            }
        }

        auth.AuthorizationChanged += CheckOwner;
        try
        {
            CheckOwner();
            request.Token.ThrowIfCancellationRequested();
            var result = await send(request.Token);
            CheckOwner();
            request.Token.ThrowIfCancellationRequested();
            return result;
        }
        finally
        {
            auth.AuthorizationChanged -= CheckOwner;
        }
    }
}
