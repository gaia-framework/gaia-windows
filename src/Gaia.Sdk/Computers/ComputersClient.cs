using System.Net.Http.Json;
using System.Text.Json;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Computers;

public sealed class ComputersClient(HttpClient http, IGaiaEndpointProvider endpoint, IGaiaTokenProvider tokens,
    IGaiaAuthRefreshHandler refresh) : GaiaApiClient(http, endpoint, tokens, refresh)
{
    public Task<ComputerInventory> ListAsync(string? conversationId = null, string? cursor = null,
        CancellationToken cancellationToken = default)
        => ReadAsync<ComputerInventory>(HttpMethod.Get, "/computers" + Query(cursor, conversationId), null, cancellationToken);

    public Task<ComputerInventory> ListPageAsync(int limit, string? conversationId = null, string? cursor = null,
        CancellationToken cancellationToken = default)
        => ReadAsync<ComputerInventory>(HttpMethod.Get, "/computers" + Query(cursor, conversationId, limit), null, cancellationToken);

    public async Task<Computer> PersonalAsync(CancellationToken cancellationToken = default)
    {
        var inventory = await ListPageAsync(1, cancellationToken: cancellationToken);
        var profile = inventory.PersonalProfile ?? throw new InvalidOperationException("Hosted personal Computers are unavailable.");
        return await CreateAsync("My Computer", profile.Id, cancellationToken);
    }

    public Task<Computer> InspectAsync(string id, CancellationToken cancellationToken = default)
        => ReadAsync<Computer>(HttpMethod.Get, Path(id), null, cancellationToken);

    public Task<ComputerWorkspacePage> WorkspacesAsync(string id, string? cursor = null, CancellationToken cancellationToken = default)
        => ReadAsync<ComputerWorkspacePage>(HttpMethod.Get, Path(id) + "/workspaces" + Query(cursor), null, cancellationToken);

    public Task<ComputerWorkspacePage> WorkspacePageAsync(string id, int limit, string? cursor = null, CancellationToken cancellationToken = default)
        => ReadAsync<ComputerWorkspacePage>(HttpMethod.Get, Path(id) + "/workspaces" + Query(cursor, limit: limit), null, cancellationToken);

    public async Task<string?> FindDesktopAsync(string conversationId, string? computerId = null,
        CancellationToken cancellationToken = default)
    {
        var inventory = await ListAsync(conversationId, cancellationToken: cancellationToken);
        var preferred = computerId ?? inventory.ConversationComputerId ?? inventory.DefaultComputerId;
        var checkedIds = new HashSet<string>();
        var seenCursors = new HashSet<string>();
        while (true)
        {
            var ids = inventory.Computers.Select(computer => computer.Id).Prepend(preferred).OfType<string>();
            foreach (var id in ids.Where(checkedIds.Add))
            {
                var desktop = await FindDesktopOnComputerAsync(id, conversationId, cancellationToken);
                if (desktop is not null) return desktop;
            }

            if (inventory.NextCursor is not { } cursor || !seenCursors.Add(cursor)) return null;
            inventory = await ListAsync(conversationId, cursor, cancellationToken);
        }
    }

    private async Task<string?> FindDesktopOnComputerAsync(string computerId, string conversationId, CancellationToken token)
    {
        string? cursor = null;
        var seen = new HashSet<string>();
        do
        {
            var page = await WorkspacesAsync(computerId, cursor, token);
            var desktop = page.Workspaces.FirstOrDefault(workspace => workspace.ConversationId == conversationId
                && workspace.Status == "running" && workspace.Durable == true && workspace.Gui != false);
            if (desktop is not null) return desktop.Id;
            cursor = page.NextCursor;
        } while (cursor is not null && seen.Add(cursor));

        return null;
    }

    public Task<Computer> CreateAsync(string name, string? profileId, CancellationToken cancellationToken = default)
        => ReadAsync<Computer>(HttpMethod.Post, "/computers", new { name, profileId }, cancellationToken);

    public async Task SetPreferenceAsync(string? computerId, string? conversationId, CancellationToken cancellationToken = default)
    {
        using var response = await SendPreferenceAsync(computerId, conversationId, cancellationToken);
    }

    public async Task<ComputerPreference> UpdatePreferenceAsync(string? computerId, string? conversationId = null, CancellationToken cancellationToken = default)
    {
        using var response = await SendPreferenceAsync(computerId, conversationId, cancellationToken);
        return await response.Content.ReadFromJsonAsync<ComputerPreference>(cancellationToken: cancellationToken)
            ?? throw new JsonException("The Computer preference response was empty.");
    }

    private Task<HttpResponseMessage> SendPreferenceAsync(string? computerId, string? conversationId, CancellationToken cancellationToken)
    {
        // A null computerId explicitly clears the preference.
        var body = new Dictionary<string, object?> { ["computerId"] = computerId };
        if (conversationId is not null) body["conversationId"] = conversationId;

        return SendAsync(token => CreateJsonRequest(HttpMethod.Put, "/computers/preference", body, token), cancellationToken);
    }

    public async Task OperateAsync(string id, string action, Guid operationId, CancellationToken cancellationToken = default)
        => await ApplyOperationAsync(id, action, operationId, cancellationToken);

    public async Task<Computer?> ApplyOperationAsync(string id, string action, Guid operationId, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(token => CreateJsonRequest(HttpMethod.Post,
            Path(id) + "/operations", new { action, operationId }, token), cancellationToken);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
        var confirmed = action == "delete" ? result.ValueKind == JsonValueKind.Null :
            result.ValueKind == JsonValueKind.Object && result.TryGetProperty("id", out var key) && key.GetString() == id;
        if (!confirmed) throw new JsonException("The server did not confirm this Computer operation.");
        return result.ValueKind == JsonValueKind.Null ? null : result.Deserialize<Computer>(GaiaJson.Options);
    }

    private async Task<T> ReadAsync<T>(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(token => CreateJsonRequest(method, path, body, token), cancellationToken);
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
            ?? throw new JsonException("The Computer response was empty.");
    }

    private static string Path(string id) => "/computers/" + Uri.EscapeDataString(id);

    private static string Query(string? cursor, string? conversationId = null, int limit = 50)
    {
        var query = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"?limit={limit}");
        if (cursor is not null) query += "&cursor=" + Uri.EscapeDataString(cursor);
        if (conversationId is not null) query += "&conversationId=" + Uri.EscapeDataString(conversationId);
        return query;
    }
}
