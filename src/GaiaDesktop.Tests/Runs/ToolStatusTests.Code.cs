using System.Reflection;
using System.Text.Json;
using Gaia.Sdk.Code;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Core;
using Gaia.Sdk.Runs;
using GaiaDesktop.Services.Events;
using GaiaDesktop.Services.Runs;
using GaiaDesktop.Shared.Factories;
using GaiaDesktop.Shared.Factories.ViewModels;
using GaiaDesktop.Shared.Mappers.ViewModels;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Files;
using GaiaDesktop.Shared.Services.Models;
using GaiaDesktop.Shared.Services.Session;
using GaiaDesktop.Shared.ViewModels.Code;
using GaiaDesktop.Shared.ViewModels.Pages;
using Stub = GaiaDesktop.Tests.ChatImageDraftSettingsTests.InterfaceStub;

namespace GaiaDesktop.Tests;

public sealed partial class ToolStatusTests
{
    [Theory]
    [InlineData("withdraw suggestions", "get_weather")]
    [InlineData("withdraw task controls", "get_weather,prepare_code_task")]
    [InlineData("enable task controls", "get_weather,prepare_code_task")]
    [InlineData("renew token", "get_weather,prepare_code_task")]
    [InlineData("change account", "get_weather")]
    [InlineData("reopen chat", "get_weather")]
    public async Task AttachmentPreparationCanOnlyNarrowTheOriginalCodeTools(string change, string expected)
    {
        var converting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var converted = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var files = DispatchProxy.Create<IImageFileService, Stub>();
        ((Stub)files).Handler = (method, _) =>
        {
            if (method.Name != nameof(IImageFileService.ConvertImageToDataUrl)) return Stub.Empty(method.ReturnType);

            converting.TrySetResult();
            return converted.Task;
        };

        var authority = new InteractiveAnswerSessionTests.Authority();
        var requests = new List<CreateRunRequestDto>();
        using var http = new HttpClient(new Handler(async request =>
        {
            switch (request.RequestUri!.AbsolutePath)
            {
                case "/code/capabilities":
                    var access = new CodeCapabilities(true, 1, true, true, []) { ChatTasks = true, ChatDelegation = true };
                    return Response(JsonSerializer.Serialize(access, GaiaJson.Options));
                case "/code/sessions":
                    return Response(JsonSerializer.Serialize(new CodeSessionList([]), GaiaJson.Options));
                case "/runs":
                    var body = await request.Content!.ReadAsStringAsync();
                    requests.Add(JsonSerializer.Deserialize<CreateRunRequestDto>(body, GaiaJson.Options)!);
                    return Response("""{"runId":"run","status":"queued"}""");
                case "/runs/run":
                    return Response("""{"id":"run","conversationId":"chat","status":"completed"}""");
                case "/runs/run/result":
                    return Response("""{"runId":"run","status":"completed","message":{"id":"answer","role":"assistant","content":[{"type":"text","text":"Done"}]}}""");
                default:
                    throw new InvalidOperationException(request.RequestUri.AbsolutePath);
            }
        }));
        var coding = new ChatCodeViewModel(new(http, authority, authority, authority), authority, authority);
        using var page = CreateCodePage(http, files, coding);
        await coding.RefreshAsync(page.CurrentConversation, [], true, default);
        coding.Suggestions = true;
        coding.Controls = change == "withdraw task controls";
        var initial = coding.ToolsFor(page.CurrentConversation);
        Assert.Contains("prepare_code_task", initial);
        Assert.Equal(coding.Controls, initial.Contains("start_code_task", StringComparer.Ordinal));

        page.AttachedImages.Add("review.png");
        page.UserInput = "Review this image";

        var send = page.SendMessage();
        await converting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(requests);
        switch (change)
        {
            case "withdraw suggestions":
                coding.Suggestions = false;
                break;
            case "withdraw task controls":
                coding.Controls = false;
                break;
            case "enable task controls":
                coding.Controls = true;
                break;
            case "renew token":
                authority.Renew(false);
                break;
            case "change account":
                authority.Renew(true);
                break;
            case "reopen chat":
                page.IsActiveViewModel = false;
                page.IsActiveViewModel = true;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(change));
        }

        converted.SetResult("data:image/png;base64,AQID");
        await send.WaitAsync(TimeSpan.FromSeconds(5));
        var posted = Assert.Single(requests);
        Assert.Equal(expected.Split(','), posted.Tools!.Select(tool => tool.Name));
        Assert.Equal("data:image/png;base64,AQID", posted.Content[^1].Url);
    }

    private static ChatPageViewModel CreateCodePage(HttpClient http, IImageFileService files, ChatCodeViewModel coding)
    {
        var settings = new Settings();
        settings.Set(UserSettings.ToolsEnabled, true);
        settings.Set(UserSettings.SelectedTools, "get_weather,start_code_task_automatic");
        var events = new EventAggregator();
        var logger = new Logger();
        var runs = new RunService(files, settings, events, new RunsClient(http, new Endpoint(), null!, null!), logger);
        var models = DispatchProxy.Create<IModelManagerService, Stub>();
        ((Stub)models).Handler = (method, _) =>
        {
            if (method.Name == nameof(IModelManagerService.SupportsInput)) return true;
            return Stub.Empty(method.ReturnType);
        };
        return new ChatPageViewModel(new Dispatcher(), settings, files, null!, null!, null!, null!, new ReadAloud(),
            null!, events, null!, new ChatMessageViewModelFactory(), null!, new ChatMessageViewModelMapper(),
            new ChatRequestBuilderFactory(new()), new ChatSettingsFactory(settings), logger,
            DispatchProxy.Create<IAppNotificationService, Stub>(), runs, new ConversationStore(),
            DispatchProxy.Create<IUserSessionService, Stub>(), null!, new AudioSession(), null!, models, coding: coding)
        {
            CurrentConversation = new() { Id = "chat", Model = "test" },
            IsActiveViewModel = true
        };
    }
}
