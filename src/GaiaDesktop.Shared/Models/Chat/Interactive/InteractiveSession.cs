using System.Security.Cryptography;
using System.Text;
using Gaia.Sdk.Contracts.Models.Tools;
using Gaia.Sdk.Core;
using Gaia.Sdk.Users;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Tools;

namespace GaiaDesktop.Shared.Models.Chat.Interactive;

public static class InteractiveTools
{
    public static bool Regular(string name) => name.Trim() is not ("present_ui" or "interactiveAnswers") &&
        !ViewModels.Code.ChatCodeViewModel.ReservedTool(name.Trim());

    public static bool Offered(ToolsResponse? response) => response?.Tools.Any(t =>
        t.Provider == "gaia-framework" && t.Id == "interactiveAnswers" &&
        t.Functions.Any(f => f.Name == "present_ui")) == true;

    public static string[] RunNames(IEnumerable<string> selected, bool enabled, DefaultChatRequest request)
    {
        if (request.SuppressClientTools) return [];
        var names = enabled
            ? selected.Where(Regular).Where(name => name != "edit_image" || !request.SuppressImageEditing)
                .Distinct(StringComparer.Ordinal).ToList()
            : [];
        if (request.Interactive) names.Add("present_ui");
        names.AddRange(request.CodeTools);
        return [.. names];
    }
}

public sealed class InteractiveSession(IGaiaEndpointProvider endpoint, IGaiaTokenProvider tokenProvider,
    IUsersClient users, IUserSettingsService settings, IToolService tools, IAnswerStateClient state)
{
    private readonly long? generation = (tokenProvider as IGaiaAuthorizationNotifications)?.AuthorizationGeneration;
    private readonly string backend = endpoint.ApiBaseUrl;
    private string? key;

    public bool Current => generation != null &&
        generation == (tokenProvider as IGaiaAuthorizationNotifications)?.AuthorizationGeneration &&
        backend == endpoint.ApiBaseUrl;

    public IAnswerStateClient State => Current ? state : throw new InvalidOperationException("Account changed.");

    public int Mode
    {
        get => Current && key != null && settings.Get(key, 0) is >= 1 and <= 2 and var mode ? mode : 0;
        set
        {
            if (Current && key != null && value is >= 0 and <= 2) settings.Set(key, value);
        }
    }

    public async Task<bool> DiscoverAsync(bool settingsPage, ToolsResponse? catalog = null)
    {
        try
        {
            if (!Current || string.IsNullOrWhiteSpace(tokenProvider.GetAccessToken())) return false;
            var user = await users.GetCurrentAsync();
            if (!Current || string.IsNullOrWhiteSpace(user.Id)) return false;
            key = PreferenceKey(backend, user.Id);
            if (!settingsPage && Mode == 0) return false;
            catalog ??= await tools.ListToolsAsync();
            return Current && InteractiveTools.Offered(catalog);
        }
        catch
        {
            return false;
        }
    }

    public static string PreferenceKey(string endpoint, string userId) =>
        "Interactive." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint.TrimEnd('/') + "\n" + userId)));
}

public sealed record AnswerKey(string Conversation, string Message, string Invocation);
public sealed record AnswerState(int Revision, Dictionary<string, string> Values);

public interface IAnswerStateClient
{
    Task<AnswerState> GetAsync(AnswerKey key);
    Task<AnswerState> PutAsync(AnswerKey key, AnswerState state);
}
