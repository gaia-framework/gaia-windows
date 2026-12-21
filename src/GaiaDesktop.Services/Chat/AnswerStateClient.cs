using Gaia.Sdk.Core;
using GaiaDesktop.Shared.Models.Chat.Interactive;

namespace GaiaDesktop.Services.Chat;

public sealed class AnswerStateClient(HttpClient http, IGaiaEndpointProvider endpoint,
    IGaiaTokenProvider tokens, IGaiaAuthRefreshHandler refresh)
    : GaiaApiClient(http, endpoint, tokens, refresh), IAnswerStateClient
{
    private readonly AnswerRequestScope scope = new(endpoint, tokens);

    private static string Segment(string id) => string.IsNullOrWhiteSpace(id) || id is "." or ".."
        ? throw new ArgumentException("Invalid interactive answer identifier.", nameof(id))
        : Uri.EscapeDataString(id);

    private static string Path(AnswerKey key) =>
        $"/conversations/{Segment(key.Conversation)}/messages/{Segment(key.Message)}/interactive-state/{Segment(key.Invocation)}";

    public Task<AnswerState> GetAsync(AnswerKey key) =>
        scope.RunAsync(token => GetJsonAsync<AnswerState>(Path(key), token));

    public Task<AnswerState> PutAsync(AnswerKey key, AnswerState state) =>
        scope.RunAsync(token => SendJsonAsync<AnswerState>(HttpMethod.Put, Path(key), state, token));
}
