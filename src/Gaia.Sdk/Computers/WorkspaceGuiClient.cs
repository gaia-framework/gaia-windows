using System.Net.Http.Json;
using System.Text.Json;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Computers;

/// <summary>Desktop commands use the caller's view, revision and operation identity throughout recovery.</summary>
public sealed class WorkspaceGuiClient(HttpClient http, IGaiaEndpointProvider endpoint, IGaiaTokenProvider tokens,
    IGaiaAuthRefreshHandler refresh) : GaiaApiClient(http, endpoint, tokens, refresh)
{
    private static string Path(string id) => "/workspaces/runs/" + Uri.EscapeDataString(id);

    public async Task<DesktopWorkspace> WorkspaceAsync(string id, CancellationToken token = default)
    {
        using var response = await SendAsync(bearer =>
        {
            var request = CreateJsonRequest(HttpMethod.Get, Path(id), null, bearer);
            request.Headers.Accept.ParseAdd("application/vnd.gaia.workspace.v2+json, application/json;q=0.9");
            return request;
        }, HttpCompletionOption.ResponseContentRead, token);

        return await ReadAsync<DesktopWorkspace>(response, token);
    }

    public Task<DesktopState> InspectAsync(string id, DesktopView view, CancellationToken token = default)
    {
        var query = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"?viewId={Uri.EscapeDataString(view.ViewId)}&generation={view.Generation}&parentRunId={Uri.EscapeDataString(view.ParentRunId)}");
        return SendJsonAsync<DesktopState>(HttpMethod.Get, Path(id) + "/gui/control" + query, null, token);
    }

    public Task<DesktopState> ControlAsync(string id, DesktopView view, long? expectedRevision, string target, CancellationToken token = default)
    {
        var body = new Dictionary<string, object?>
        {
            ["viewId"] = view.ViewId, ["generation"] = view.Generation, ["parentRunId"] = view.ParentRunId,
            ["expectedRevision"] = expectedRevision, ["target"] = target,
        };
        return SendJsonAsync<DesktopState>(HttpMethod.Post, Path(id) + "/gui/control", body, token);
    }

    public async Task<DesktopCommand> InputAsync(string id, DesktopView view, long expectedRevision, Guid operationId,
        DesktopInput input, CancellationToken token = default)
    {
        var body = new { view.ViewId, view.Generation, view.ParentRunId, expectedRevision, operationId, input };
        using var response = await SendAsync(bearer => CreateJsonRequest(HttpMethod.Post, Path(id) + "/gui/input", body, bearer), token);
        var command = await ReadAsync<DesktopCommand>(response, token);
        if (response.Headers.TryGetValues("X-GAIA-Control-Revision", out var values)
            && long.TryParse(string.Join(",", values), out var revision) && revision > expectedRevision)
            return command with { ControlRevision = revision };

        return command;
    }

    public async Task<bool> DragSampleAsync(string id, DesktopView view, Guid operationId, long epoch, long sequence,
        DesktopPoint point, bool release, IReadOnlyList<DesktopPoint>? buttonEdges = null, CancellationToken token = default)
    {
        var body = new { view.ViewId, view.Generation, view.ParentRunId, operationId, epoch, sequence, point.X, point.Y, release, buttonEdges };
        var result = await SendJsonAsync<DragReceipt>(HttpMethod.Post, Path(id) + "/gui/input/drag", body, token);
        return result.Accepted;
    }

    public Task<DesktopCommand> ResultAsync(string id, DesktopResultRequest original, CancellationToken token = default)
        => SendJsonAsync<DesktopCommand>(HttpMethod.Post, Path(id) + "/gui/input/result", original, token);

    public Task<DesktopPerformance> PerformanceAsync(string id, DesktopView view, CancellationToken token = default)
        => SendJsonAsync<DesktopPerformance>(HttpMethod.Post, Path(id) + "/gui/performance", view, token);

    public Task<DesktopScreenshot> ScreenshotAsync(string id, DesktopView view, Guid operationId, CancellationToken token = default)
        => SendJsonAsync<DesktopScreenshot>(HttpMethod.Post, Path(id) + "/gui/screenshot",
            new { view.ViewId, view.Generation, view.ParentRunId, operationId }, token);

    /// <summary>Dispose the returned session when viewing ends. A LiveKit consumer must disconnect when its lease ends.</summary>
    public async Task<DesktopVideoSession> OpenVideoAsync(string id, DesktopView view, int frameRate = 12,
        bool localCursor = false, bool allowLiveKit = true, CancellationToken token = default)
    {
        if (frameRate is not (12 or 30 or 60)) throw new ArgumentOutOfRangeException(nameof(frameRate));
        var accept = "application/vnd.gaia.vp8" + (frameRate == 12 ? "" : "; fps=" + frameRate)
            + (localCursor ? "; cursor=local" : "") + (allowLiveKit ? "; q=1, application/vnd.gaia.livekit+ndjson" : "");

        var response = await SendAsync(bearer =>
        {
            var request = CreateJsonRequest(HttpMethod.Post, Path(id) + "/gui/video", view, bearer);
            request.Headers.Accept.ParseAdd(accept);
            return request;
        }, HttpCompletionOption.ResponseHeadersRead, token);

        try
        {
            return await DesktopVideoSession.OpenAsync(response, frameRate, localCursor, allowLiveKit, token);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken token)
        => await response.Content.ReadFromJsonAsync<T>(GaiaJson.Options, token) ?? throw new JsonException("The desktop response was empty.");

    private sealed record DragReceipt(bool Accepted);
}
