using Gaia.Sdk.Core;
using GaiaDesktop.Shared.Models.Chat.Interactive;

namespace GaiaDesktop.Services.Chat;

public sealed class AnswerStateClient(HttpClient http, IGaiaEndpointProvider endpoint,
    IGaiaTokenProvider tokens, IGaiaAuthRefreshHandler refresh)
    : GaiaApiClient(http, endpoint, tokens, refresh), IAnswerStateClient
{
    private static string Segment(string id) => string.IsNullOrWhiteSpace(id) || id is "." or ".."
        ? throw new ArgumentException("Invalid interactive answer identifier.", nameof(id))
        : Uri.EscapeDataString(id);

    private static string Path(AnswerKey key) =>
        $"/conversations/{Segment(key.Conversation)}/messages/{Segment(key.Message)}/interactive-state/{Segment(key.Invocation)}";

    public Task<AnswerState> GetAsync(AnswerKey key) => GetJsonAsync<AnswerState>(Path(key));

    public Task<AnswerState> PutAsync(AnswerKey key, AnswerState state) =>
        SendJsonAsync<AnswerState>(HttpMethod.Put, Path(key), state);
}
