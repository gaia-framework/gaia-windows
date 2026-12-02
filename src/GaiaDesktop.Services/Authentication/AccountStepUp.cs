using System.Net;
using Gaia.Sdk.Core;

namespace GaiaDesktop.Services.Authentication;

internal static class AccountStepUp
{
    public static Task RunAsync(Func<string?, Task> perform, Func<Task<string>> verify, CancellationToken cancellationToken) =>
        RunAsync(async proof =>
        {
            await perform(proof);
            return true;
        }, verify, cancellationToken);

    public static async Task<T> RunAsync<T>(Func<string?, Task<T>> perform, Func<Task<string>> verify, CancellationToken cancellationToken)
    {
        try
        {
            return await perform(null);
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.Forbidden && error.Code == "assurance_required")
        {
            cancellationToken.ThrowIfCancellationRequested();
            var proof = await verify();
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(proof))
                throw new InvalidOperationException("Passkey verification did not return a proof.");
            return await perform(proof);
        }
    }
}
