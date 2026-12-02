using System.Net;
using System.Reflection;
using System.Text.Json;
using Gaia.Sdk.Conversations;
using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Dto.Voice;
using Gaia.Sdk.Contracts.Models.Conversations;
using GaiaDesktop.Shared.Models.Prompts;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.ViewModels.Pages;

namespace GaiaDesktop.Tests;

public sealed class StandaloneVoiceToolsTests
{
    [Theory]
    [InlineData(true, true, " lookup , calculator ", true)]
    [InlineData(true, true, "", true)]
    [InlineData(true, false, "lookup", false)]
    [InlineData(false, true, "lookup", false)]
    public async Task LiveConversationCapturesEnabledToolSelectionBeforeConnection(
        bool live,
        bool enabled,
        string selected,
        bool expected)
    {
        CreateConversationParams? captured = null;
        object Stub(Type contract)
        {
            var proxy = DispatchProxy.Create(contract, typeof(ChatImageDraftSettingsTests.InterfaceStub));
            ((ChatImageDraftSettingsTests.InterfaceStub)proxy).Handler = (method, args) =>
            {
                if (method.Name == "RunOnUIThreadAsync")
                {
                    ((Action)args![0]!)();

                    return Task.CompletedTask;
                }

                if (method.Name == "ResolveAsync")
                    return Task.FromResult(new DefaultPromptResolution(DefaultPromptResolutionStatus.None));

                if (method.Name == "Get")
                {
                    if ((string)args![0]! == UserSettings.ToolsEnabled)
                        return enabled;

                    if ((string)args[0]! == UserSettings.SelectedTools)
                        return selected;
                }

                if (method.Name == "CreateConversationAsync")
                {
                    captured = (CreateConversationParams)args![0]!;

                    // Stop before any transport or audio is created.
                    return Task.FromException<Conversation?>(new InvalidOperationException("Captured admission input"));
                }

                return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
            };

            return proxy;
        }

        var constructor = typeof(VoiceChatViewModel).GetConstructors().Single();
        using var page = (VoiceChatViewModel)constructor.Invoke(constructor.GetParameters().Select(p => p.ParameterType == typeof(IConversationService) || !p.IsOptional ? Stub(p.ParameterType) : null).ToArray());
        page.SelectedVoiceModel = new VoiceModelDto
        {
            Runtime = live ? "live" : "realtime",
            ProtocolVersion = 1,
            WebsocketRoute = live ? "/live" : "/realtime"
        };
        await (Task)typeof(VoiceChatViewModel).GetMethod("ConnectAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(page, null)!;

        Assert.NotNull(captured);

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(captured, GaiaJson.Options));

        Assert.Equal(expected, json.RootElement.TryGetProperty("tools", out var tools));

        if (expected)
            Assert.Equal(selected.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), tools.EnumerateArray().Select(t => t.GetProperty("name").GetString()));
    }

    [Fact]
    public async Task ConversationClientSendsToolSelectionIncludingExplicitEmptySelection()
    {
        foreach (var tools in new[]
        {
            "[{\"name\":\"lookup\"}]",
            "[]"
        }

        )
        {
            string? body = null;
            var client = new ConversationsClient(new HttpClient(new Handler(async request =>
            {
                body = await request.Content!.ReadAsStringAsync();

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"id\":\"conversation\",\"title\":\"Voice\"}")
                };
            })), new Endpoint(), new Token(), new Refresh());
            await client.CreateConversationAsync(JsonSerializer.Deserialize<CreateConversationParams>("{\"title\":\"Voice\",\"tools\":" + tools + "}", GaiaJson.Options)!);

            using var json = JsonDocument.Parse(body!);

            Assert.Equal(tools, json.RootElement.GetProperty("tools").GetRawText());
        }
    }

    private sealed class Endpoint : IGaiaEndpointProvider
    {
        public string ApiBaseUrl => "https://gaia.test";
    }

    private sealed class Token : IGaiaTokenProvider
    {
        public string? GetAccessToken() => "fixture";
    }

    private sealed class Refresh : IGaiaAuthRefreshHandler
    {
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> callback) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => callback(request);
    }
}
