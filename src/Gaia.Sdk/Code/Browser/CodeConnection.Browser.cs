using System.Text.Json;

namespace Gaia.Sdk.Code;

public sealed partial class CodeConnection
{
    private Task<T> BrowserAsync<T>(string taskId, object payload, CancellationToken token) =>
        Sessions.ReadWorkspaceAsync<T>(HttpMethod.Post, CodeSessionsClient.Path(taskId) + "/browser", payload, token);

    public async Task<CodeBrowserCatalog> ListBrowserTargetsAsync(string taskId, CancellationToken token = default)
    {
        var catalog = await BrowserAsync<CodeBrowserCatalog>(taskId, new { op = "list" }, token);
        if (catalog.Targets == null || catalog.Targets.Any(item => item is not { Valid: true }))
            throw new JsonException("Invalid browser targets.");

        catalog.Session?.Checked();
        return catalog;
    }

    public async Task<CodeBrowserSession> OpenBrowserAsync(string taskId, CodeBrowserTarget target,
        string? address, int width, int height, CancellationToken token = default)
    {
        if (target.Kind == "workspace" && string.IsNullOrWhiteSpace(address)) address = "index.html";
        if (!target.Valid || !target.AllowsAddress(address) || !CodeDebugRequest.ValidViewport(width, height))
            throw new ArgumentException("Invalid browser target or address.");

        object payload = address == null
            ? new { op = "open", targetId = target.Id, width, height }
            : new { op = "open", targetId = target.Id, width, height, address };
        var session = await BrowserAsync<CodeBrowserSession>(taskId, payload, token);
        if (session.TargetId != target.Id || session.Kind != target.Kind || session.Controller != "human")
            throw new JsonException("Unexpected browser target or owner.");

        return session.Checked();
    }

    public async Task<CodeBrowserSession> ControlBrowserAsync(string taskId, CodeBrowserSession current,
        CodeBrowserCommand command, CancellationToken token = default)
    {
        var next = await BrowserAsync<CodeBrowserSession>(taskId, command.ForSession(current), token);
        return next.Checked(current);
    }

    public async Task CloseBrowserAsync(string taskId, CodeBrowserSession current, CancellationToken token = default)
    {
        var result = await BrowserAsync<CloseResult>(taskId, new { op = "close", current.Id, current.Version }, token);
        if (!result.Closed) throw new JsonException("Browser stop was not confirmed.");
    }
}
