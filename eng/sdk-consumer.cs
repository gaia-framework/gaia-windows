#nullable enable

using Gaia.Sdk.Assistants;
using Gaia.Sdk.Core;
using Gaia.Sdk.Protocol;
using System.Net;
using System.Net.Http.Json;

namespace Gaia.Sdk.SmokeTests;

internal static class Program
{
    public static async Task Main(string[] args)
    {
        using var http = new HttpClient(new FixtureTransport()) { BaseAddress = new Uri("https://gaia.example/api/v1/") };
        var host = new FixtureHost();
        var client = new AssistantsClient(http, host, host, host);
        var assistant = await client.GetAssistantAsync("workshop");
        if (assistant.Name != "Workshop" || !(assistant.Delegation?.Enabled ?? false))
            throw new InvalidOperationException("Unexpected assistant response from the packaged client.");

        using var request = AssistantsRequests.GetAssistant(assistant.Id);
        if (request.RequestUri is null || new Uri(http.BaseAddress, request.RequestUri).AbsolutePath != "/api/v1/assistants/workshop")
            throw new InvalidOperationException("Incorrect protocol request path.");

        var protocol = new GaiaProtocolClient(http, host, host, host);
        if ((await protocol.GetAssistantAsync("workshop")).Assistant.Name != assistant.Name)
            throw new InvalidOperationException("Typed protocol and domain client disagree.");
        if (args.Length == 1) ContractExamples.Verify(args[0]);
        Console.WriteLine("Standalone NuGet consumer passed.");
    }
}

sealed class FixtureHost : IGaiaEndpointProvider, IGaiaTokenProvider, IGaiaAuthRefreshHandler
{
    public string ApiBaseUrl => "https://gaia.example/api/v1";
    public string GetAccessToken() => "fixture";
    public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("Unexpected token refresh.");
}

sealed class FixtureTransport : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method != HttpMethod.Get || request.RequestUri?.AbsolutePath != "/api/v1/assistants/workshop"
            || request.Headers.Authorization?.Parameter != "fixture")
            throw new InvalidOperationException("Incorrect authenticated request.");
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { assistant = new { id = "workshop", name = "Workshop", model = "fixture", instructions = "Help", description = "", createdAt = "2026-01-01T00:00:00Z", createdBy = "owner", delegation = new { enabled = true } } }),
        });
    }
}
