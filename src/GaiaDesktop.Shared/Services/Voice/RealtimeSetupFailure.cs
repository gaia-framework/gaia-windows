using System.Text.Json;

namespace GaiaDesktop.Shared.Services.Voice;

internal static class RealtimeSetupFailure
{
    // Do not echo a provider's response, which can contain endpoint and account details.
    internal static string Describe(JsonElement error) =>
        error.GetRawText().Contains("OperationNotSupported", StringComparison.OrdinalIgnoreCase)
            ? "This deployment does not support realtime voice. Choose another model or ask your administrator to check the deployment."
            : "The voice session could not start. Try another model or ask your administrator to check the provider settings.";
}
