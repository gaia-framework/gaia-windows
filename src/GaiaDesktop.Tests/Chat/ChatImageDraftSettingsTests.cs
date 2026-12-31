using System.Reflection;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Conversations;
using Gaia.Sdk.Contracts.Dto.Media;
using Gaia.Sdk.Contracts.Models.Model;
using Gaia.Sdk.Core;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Services.Files;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.Shared.ViewModels.Dialogs;
using GaiaDesktop.Shared.Services.Models;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.Models.Dialogs;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Services.Events;

namespace GaiaDesktop.Tests;

public sealed class ChatImageDraftSettingsTests
{
    [Theory]
    [InlineData(true, "layerize_image", "Ask to separate")]
    [InlineData(true, "edit_image, layerize_image", "Describe your edits or ask to separate")]
    [InlineData(true, "edit_image", "Describe your image edits")]
    [InlineData(false, "edit_image,layerize_image", "Enable image tools")]
    public void SavedImageGuidanceReflectsEnabledTools(bool enabled, string tools, string expected)
    {
        using var page = CreateViewModel((method, args) => method.Name switch
        {
            "FindModel" => new ModelInfo { SupportsTools = true },
            "Get" when Equals(args?[0], UserSettings.ToolsEnabled) => enabled,
            "Get" when Equals(args?[0], UserSettings.SelectedTools) => tools,
            _ => InterfaceStub.Empty(method.ReturnType),
        });
        page.CurrentConversation = new() { Model = "regular" };
        page.ApplyImageCapabilities(new() { Enabled = true });

        Assert.StartsWith(expected, page.ImageEditingGuidance, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "", null)]
    [InlineData("project", "", null)]
    [InlineData("project", "assistant", "assistant")]
    public void DelegatingFromChatUsesItsActualScopeAndPreservesDrafts(string? project, string assistant, string? expectedAssistant)
    {
        using var page = CreateViewModel((method, _) => InterfaceStub.Empty(method.ReturnType));
        page.CurrentConversation = ConversationViewModel.FromDto(new() { Id = "saved", Fresh = false, ProjectId = project, AssistantId = assistant });
        var origin = page.GetDelegationOrigin();
        Assert.NotNull(origin);
        Assert.Equal(project, origin.ProjectId);
        Assert.Equal(expectedAssistant, origin.AssistantId);

        page.IsRecording = true;
        Assert.Null(page.GetDelegationOrigin());
        page.IsRecording = false;
        page.UserInput = "Keep this draft";
        Assert.Null(page.GetDelegationOrigin());
        page.UserInput = "";
        Assert.True(page.UseImageForEdit(new MessageContentItem { Type = "image", MediaId = "saved-image" }));
        Assert.Null(page.GetDelegationOrigin());
        Assert.Single(page.SavedImageReferences);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public void UnknownOrFreshChatDoesNotOfferDelegation(bool? fresh)
    {
        using var page = CreateViewModel((method, _) => InterfaceStub.Empty(method.ReturnType));
        page.CurrentConversation = new() { Id = "saved", Fresh = fresh };
        Assert.Null(page.GetDelegationOrigin());
    }

    [Fact]
    public async Task AskAboutMailStartsUnsentWithoutCopyingOrReplacingAnExistingDraft()
    {
        using var drafts = new ChatComposerDraftSession(new EventAggregator());
        drafts.Save("new:default", "Existing draft", ["private.jpg"], []);

        using (var model = CreateViewModel((method, _) => InterfaceStub.Empty(method.ReturnType), drafts))
        {
            await model.InitializeDeskMailChatAsync();
            Assert.Null(model.CurrentConversation.Id);
            Assert.False(model.CurrentConversation.Fresh);
            Assert.Null(model.CurrentConversation.ProjectId);
            Assert.True(string.IsNullOrEmpty(model.CurrentConversation.AssistantId));
            Assert.Empty(model.AttachedImages);
            Assert.Empty(model.Messages);
            Assert.Equal("Help me with my email. ", model.UserInput);
            model.UserInput = "Prepare a reply for my review";
        }

        using var reopened = CreateViewModel((method, _) => InterfaceStub.Empty(method.ReturnType), drafts);
        await reopened.InitializeDeskMailChatAsync();
        Assert.Equal("Prepare a reply for my review", reopened.UserInput);
        var original = drafts.Take("new:default");
        Assert.Equal("Existing draft", original!.Text);
        Assert.Equal("private.jpg", Assert.Single(original.Uploads));
    }

    [Fact]
    public async Task OnlyTheExplicitMailHandoffSelectsARegularChat()
    {
        using var model = CreateViewModel((method, _) => InterfaceStub.Empty(method.ReturnType));

        await model.InitializeDeskMailChatAsync();
        Assert.False(model.CurrentConversation.Fresh);

        await model.InitializeInstantChat();
        Assert.Null(model.CurrentConversation.Fresh);

        await model.InitializeInstantChat(isolatedDraft: true);
        Assert.Null(model.CurrentConversation.Fresh);
    }

    [Fact]
    public async Task LibraryDraftSurvivesNavigationWithoutConsumingOtherDrafts()
    {
        using var drafts = new ChatComposerDraftSession(new EventAggregator());
        drafts.Save("new:default", "Unrelated new chat", [], []);
        ChatPageViewModel CreateModel()
        {
            var constructor = typeof(ChatPageViewModel).GetConstructors().Single();
            return (ChatPageViewModel)constructor.Invoke(constructor.GetParameters().Select(parameter =>
                parameter.ParameterType == typeof(ChatComposerDraftSession) ? (object)drafts :
                parameter.ParameterType.IsInterface ? DispatchProxy.Create(parameter.ParameterType, typeof(InterfaceStub)) : null).ToArray());
        }
        using (var first = CreateModel())
        {
            await first.InitializeInstantChat(isolatedDraft: true, isolatedDraftId: "library-source");
            first.UserInput = "Keep my edit instructions";
            Assert.True(first.UseImageForEdit(new MessageContentItem { Type = "image", MediaId = "library-source" }));
        }
        using (var other = CreateModel())
        {
            await other.InitializeInstantChat(isolatedDraft: true, isolatedDraftId: "other-source");
            Assert.Empty(other.UserInput);
            Assert.Empty(other.SavedImageReferences);
        }
        using (var restored = CreateModel())
        {
            await restored.InitializeInstantChat(isolatedDraft: true, isolatedDraftId: "library-source");
            Assert.Equal("Keep my edit instructions", restored.UserInput);
            Assert.Equal("library-source", Assert.Single(restored.SavedImageReferences).MediaId);
            Assert.Null(restored.CurrentConversation.Id);
        }
        Assert.Equal("Unrelated new chat", drafts.Take("new:default")!.Text);
    }

    private sealed class ChatIdentity : IGaiaTokenProvider, IGaiaAuthorizationNotifications
    {
        public long AuthorizationGeneration { get; private set; }

        public event Action? AuthorizationChanged;

        public string? GetAccessToken() => null;

        public void Switch()
        {
            AuthorizationGeneration++;
            AuthorizationChanged?.Invoke();
        }
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public async Task ChangingChatsDuringAnEditCannotTransferPrivacySettings(bool duringDialog, bool switchOwner, bool switchServer)
    {
        var identity = new ChatIdentity();
        var endpoint = "https://original.test";
        var published = new List<ConversationDto>();
        var updates = 0;
        var optionSaves = 0;
        var dialog = new TaskCompletionSource<ChatSettingsResult?>();
        var submitting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var saving = new TaskCompletionSource<bool>();
        object? Handle(MethodInfo method, object?[]? args)
        {
            if (method.Name == "get_ApiBaseUrl")
                return endpoint;
            if (method.Name == "PublishChatUpdated")
                published.Add(((ChatUpdatedEvent)args![0]!).Conversation);
            if (method.Name == "ShowEditChatDialogAsync")
                return dialog.Task;
            if (method.Name == "UpdateConversationAsync")
            {
                updates++;
                submitting.SetResult();
                return saving.Task;
            }
            return InterfaceStub.Empty(method.ReturnType);
        }

        using var page = CreateViewModel(Handle, identity: identity);
        page.CurrentConversation = new() { Id = "original", WorkUpdates = "inherit", Fresh = false };
        var pending = page.EditChat();
        var other = new ConversationViewModel { Id = "other", WorkUpdates = "inherit", Fresh = false };
        if (duringDialog)
            page.CurrentConversation = other;
        dialog.SetResult(new(new ConversationDto
            { Id = "original", WorkUpdates = "on_request", WorkUpdatesChanged = true, Fresh = true, FreshChanged = true },
            () => optionSaves++));
        if (!duringDialog)
        {
            await submitting.Task.WaitAsync(TimeSpan.FromSeconds(4));
            page.CurrentConversation = other;
        }
        if (switchOwner)
            identity.Switch();
        if (switchServer)
            endpoint = "https://replacement.test";
        saving.SetResult(true);
        await pending;
        if (duringDialog || switchOwner || switchServer)
            Assert.Empty(published);
        else
        {
            var saved = Assert.Single(published);
            Assert.Equal("original", saved.Id);
            Assert.Equal("on_request", saved.WorkUpdates);
            Assert.True(saved.Fresh);
        }
        Assert.Equal(duringDialog ? 0 : 1, updates);
        Assert.Equal(0, optionSaves);
        Assert.Equal("other", other.Id);
        Assert.Equal("inherit", other.WorkUpdates);
        Assert.False(other.Fresh);
    }

    [Fact]
    public void LiveChatUpdatesRespectPrivacySettingsAndIgnoreOlderSummaries()
    {
        EventHandler<ChatUpdatedEvent>? updated = null;
        using var page = CreateViewModel((method, args) =>
        {
            if (method.Name == "add_ChatUpdated")
                updated = (EventHandler<ChatUpdatedEvent>)args![0]!;
            return InterfaceStub.Empty(method.ReturnType);
        });
        var originalDate = DateTime.UtcNow.AddDays(-1);
        page.CurrentConversation = new() { Id = "chat", Fresh = false, WorkUpdates = "inherit", CreatedAt = originalDate };
        void Push(string json)
        {
            using var document = System.Text.Json.JsonDocument.Parse(json);
            var summary = GaiaDesktop.Services.Session.UserSessionService.MapConversationSummary(document.RootElement);
            updated!(null, new() { Conversation = summary });
        }

        Push("""{"id":"chat","summaryVersion":4,"fresh":true,"workUpdates":"on_request","hasUnread":true}""");
        Push("""{"id":"chat","summaryVersion":5,"title":"Changed"}""");
        Push("""{"id":"chat","summaryVersion":3,"fresh":false,"workUpdates":"inherit"}""");
        Assert.Equal("Changed", page.CurrentConversation.Title);
        Assert.True(page.CurrentConversation.HasUnread);
        Assert.True(page.CurrentConversation.Fresh);
        Assert.Equal("on_request", page.CurrentConversation.WorkUpdates);

        Push("""{"id":"chat","summaryVersion":6,"fresh":false,"workUpdates":"inherit","hasUnread":false}""");
        Assert.False(page.CurrentConversation.HasUnread);
        Assert.Equal("Changed", page.CurrentConversation.Title);
        Assert.Equal(originalDate, page.CurrentConversation.CreatedAt);
        Assert.False(page.CurrentConversation.Fresh);
        Assert.Equal("inherit", page.CurrentConversation.WorkUpdates);
    }

    [Fact]
    public async Task SavingATitleCannotRestoreOlderPrivacySettings()
    {
        var saving = new TaskCompletionSource<bool>();
        ConversationDto? published = null;
        object? Handle(MethodInfo method, object?[]? args)
        {
            if (method.Name == "ShowEditChatDialogAsync")
            {
                var edited = (ConversationDto)args![0]!;
                edited.Title = "New title";
                return Task.FromResult<ChatSettingsResult?>(new(edited));
            }

            if (method.Name == "UpdateConversationAsync")
                return saving.Task;
            if (method.Name == "PublishChatUpdated")
                published = ((ChatUpdatedEvent)args![0]!).Conversation;

            return InterfaceStub.Empty(method.ReturnType);
        }

        using var page = CreateViewModel(Handle);
        page.CurrentConversation = new() { Id = "chat", Fresh = false, WorkUpdates = "inherit", SummaryVersion = 1 };
        var pending = page.EditChat();
        page.CurrentConversation.UpdateFromDto(new() { Id = "chat", Fresh = true, WorkUpdates = "on_request", SummaryVersion = 2 });
        saving.SetResult(true);
        await pending;

        Assert.Equal("New title", page.CurrentConversation.Title);
        Assert.True(page.CurrentConversation.Fresh);
        Assert.Equal("on_request", page.CurrentConversation.WorkUpdates);
        Assert.Equal(2, page.CurrentConversation.SummaryVersion);
        Assert.NotNull(published);
        Assert.Null(published.Fresh);
        Assert.Null(published.WorkUpdates);
        Assert.Null(published.SummaryVersion);

        var row = new ConversationViewModel { Id = "chat", HasUnread = true, ProjectId = "active", AssistantId = "assistant" };
        row.UpdateFromDto(published);
        Assert.True(row.HasUnread);
        Assert.Equal("active", row.ProjectId);
        Assert.Equal("assistant", row.AssistantId);
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    public async Task ModelSettingsPreserveTheDraftAndOnlyUpdatePersistedConversations(bool saved, bool updateSucceeded, bool cancel)
    {
        var updates = 0;
        var optionSaves = 0;
        var executions = 0;
        var originalId = saved ? "saved-conversation" : null;
        object? Handle(MethodInfo method, object?[]? args)
        {
            if (method.Name == "ShowEditChatDialogAsync")
                return Task.FromResult<ChatSettingsResult?>(cancel ? null : new(new ConversationDto
                {
                    Id = originalId!, Model = "native-image-model", Title = "Draft title", Instructions = "Keep these instructions",
                }, () => optionSaves++));
            if (method.Name == "UpdateConversationAsync") { updates++; return Task.FromResult(updateSucceeded); }
            if (method.Name.StartsWith("SendMessage", StringComparison.Ordinal)
                || method.Name.StartsWith("ContinueRun", StringComparison.Ordinal)
                || method.Name.StartsWith("CreateConversation", StringComparison.Ordinal)) executions++;
            return InterfaceStub.Empty(method.ReturnType);
        }
        using var model = CreateViewModel(Handle);
        model.CurrentConversation = new ConversationViewModel { Id = originalId, Model = "original-model", Title = "Original" };
        model.UserInput = "Change only this selected image";
        Assert.True(model.UseImageForEdit(new MessageContentItem { Type = "image", MediaId = "saved-image",
            Url = "https://fixture.invalid/image?signature=private", UrlExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5) }));
        await model.EditChat();
        Assert.Equal(saved && !cancel ? 1 : 0, updates);
        Assert.Equal(!cancel && (!saved || updateSucceeded) ? 1 : 0, optionSaves);
        Assert.Equal(0, executions);
        Assert.Equal(!cancel && (!saved || updateSucceeded) ? "native-image-model" : "original-model", model.CurrentConversation.Model);
        Assert.Equal(originalId, model.CurrentConversation.Id);
        Assert.Equal("Change only this selected image", model.UserInput);
        Assert.Equal("saved-image", Assert.Single(model.SavedImageReferences).MediaId);
        Assert.Null(Assert.Single(model.SavedImageReferences).Url);
        Assert.Null(Assert.Single(model.SavedImageReferences).UrlExpiresAt);
    }

    [Theory]
    [InlineData("video", "mp4")]
    [InlineData("audio", "wav")]
    [InlineData("audio", "mp3")]
    [InlineData("audio", "m4a")]
    [InlineData("audio", "ogg")]
    [InlineData("audio", "webm")]
    public async Task ChangingModelsKeepsTheClipAndUpdatesTheComposerWarning(string modality, string extension)
    {
        var nextModel = "text-only";
        object? Handle(MethodInfo method, object?[]? args) => method.Name switch
        {
            "SupportsInput" => Equals(args?[0], "multimodal") && Equals(args?[1], modality),
            "ShowEditChatDialogAsync" => Task.FromResult<ChatSettingsResult?>(new(new() { Model = nextModel })),
            _ => InterfaceStub.Empty(method.ReturnType),
        };
        using var model = CreateViewModel(Handle);
        model.CurrentConversation = new ConversationViewModel { Model = "multimodal" };
        model.UserInput = "What happens in the clip?";
        model.AttachedImages = new([$"ms-appdata:///temp/clip%20%231.{extension}", "ms-appdata:///temp/photo.png"]);
        Assert.Null(model.MediaIssue);
        await model.EditChat();
        Assert.True(model.HasMediaIssue);
        Assert.True(model.ShowMediaSettingsAction);
        Assert.False(model.SendMessageCommand.CanExecute(null));
        Assert.Equal($"clip #1.{extension}", Assert.Single(model.MediaUploads).FileName);
        Assert.Single(model.PhotoUploads);
        nextModel = "multimodal";
        await model.EditChat();
        Assert.Null(model.MediaIssue);
        Assert.False(model.ShowMediaSettingsAction);
        Assert.Equal("What happens in the clip?", model.UserInput);
        Assert.Equal(2, model.AttachedImages.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DictationRemainsActiveUntilStoppedAndDiscardsAudioOnNavigation(bool navigate)
    {
        var starts = 0;
        var stops = 0;
        var transcriptions = 0;

        object? Handle(MethodInfo method, object?[]? args)
        {
            switch (method.Name)
            {
                case "Get" when Equals(args?[0], GaiaDesktop.Shared.Models.Settings.UserSettings.SpeechToTextEnabled):
                    return true;
                case "RecordAudio":
                    starts++;
                    return Task.CompletedTask;
                case "StopRecordingAudio":
                    stops++;
                    return Task.FromResult<Stream>(new MemoryStream([1, 2]));
                case "RecognizeSpeechAsync":
                    transcriptions++;
                    return Task.FromResult("a test");
                default:
                    return InterfaceStub.Empty(method.ReturnType);
            }
        }

        using var page = CreateViewModel(Handle);
        var command = (CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)page.RecordCommand;
        await command.ExecuteAsync(null);
        Assert.True(page.IsRecording);
        Assert.Equal("Stop dictation", page.RecordActionLabel);
        Assert.False(page.CanStartRealtimeCall);

        if (navigate)
            page.CurrentConversation = new() { Model = "other" };
        else
            await command.ExecuteAsync(null);

        Assert.Equal(1, starts);
        Assert.Equal(1, stops);
        Assert.False(page.IsRecording);
        Assert.Equal(navigate ? 0 : 1, transcriptions);
        Assert.Equal(navigate ? "" : "a test", page.UserInput ?? "");
        Assert.Empty(page.MediaUploads);
    }

    [Fact]
    public async Task DetachingDuringRecorderStartupDiscardsTheRecordingEvenAfterReattaching()
    {
        var starting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recording = new MemoryStream([1, 2]);
        var stops = 0;
        var uploads = 0;
        using var page = CreateViewModel((method, args) =>
        {
            switch (method.Name)
            {
                case "Get" when Equals(args?[0], GaiaDesktop.Shared.Models.Settings.UserSettings.SpeechToTextEnabled):
                    return true;
                case "RecordAudio":
                    return starting.Task;
                case "StopRecordingAudio":
                    stops++;
                    return Task.FromResult<Stream>(recording);
                case "RecognizeSpeechAsync":
                    uploads++;
                    return Task.FromResult("stale");
                default:
                    return InterfaceStub.Empty(method.ReturnType);
            }
        });

        var start = ((IAsyncRelayCommand)page.RecordCommand).ExecuteAsync(null);
        Assert.False(start.IsCompleted);
        page.SetCompanionDetached(true);
        page.SetCompanionDetached(false);
        starting.SetResult();
        await start.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.False(page.IsRecording);
        Assert.False(recording.CanRead);
        Assert.Equal(1, stops);
        Assert.Equal(0, uploads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeavingWhileRecorderStopsDiscardsTheStreamBeforeUpload(bool dispose)
    {
        var stopped = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        var uploads = 0;
        using var page = CreateViewModel((method, args) =>
        {
            if (method.Name == "StopRecordingAudio")
                return stopped.Task;

            if (method.Name == "RecognizeSpeechAsync")
                uploads++;

            return InterfaceStub.Empty(method.ReturnType);
        });
        page.IsRecording = true;
        var stop = ((IAsyncRelayCommand)page.RecordCommand).ExecuteAsync(null);
        Assert.False(stop.IsCompleted);

        if (dispose)
            page.Dispose();
        else
            page.CurrentConversation = new() { Id = "next" };

        var recording = new MemoryStream([1, 2]);
        stopped.SetResult(recording);
        await stop.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.False(recording.CanRead);
        Assert.Equal(0, uploads);
    }

    [Theory]
    [InlineData("switch")]
    [InlineData("detach")]
    [InlineData("deactivate")]
    [InlineData("dispose")]
    public async Task LeavingIgnoresLateSpeechWithoutCancelingSharedSessionRenewal(string action)
    {
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken recognition = default;
        using var page = CreateViewModel((method, args) =>
        {
            if (method.Name == "StopRecordingAudio")
                return Task.FromResult<Stream>(new MemoryStream([1, 2]));

            if (method.Name == "RecognizeSpeechAsync")
            {
                recognition = (CancellationToken)args![1]!;
                return pending.Task;
            }

            return InterfaceStub.Empty(method.ReturnType);
        });
        page.IsActiveViewModel = true;
        page.IsRecording = true;
        page.UserInput = "draft";
        var stop = ((IAsyncRelayCommand)page.RecordCommand).ExecuteAsync(null);
        Assert.False(stop.IsCompleted);
        Assert.False(recognition.IsCancellationRequested);

        switch (action)
        {
            case "switch":
                page.CurrentConversation = new() { Id = "next" };
                break;
            case "detach":
                page.SetCompanionDetached(true);
                page.SetCompanionDetached(false);
                break;
            case "deactivate":
                page.IsActiveViewModel = false;
                page.IsActiveViewModel = true;
                break;
            case "dispose":
                page.Dispose();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action));
        }

        pending.SetResult("stale");
        await stop.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.False(recognition.CanBeCanceled);
        Assert.Equal("draft", page.UserInput);
    }

    [Fact]
    public async Task MediaOpenAndDeliveryRetryShareOneRefreshAcrossConversationChange()
    {
        var response = new TaskCompletionSource<MediaDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<CancellationToken>();
        using var page = CreateViewModel((method, args) =>
        {
            if (method.Name != "GetAsync" || !Equals(args?[0], "shared"))
                return InterfaceStub.Empty(method.ReturnType);

            requests.Add((CancellationToken)args[1]!);
            return response.Task;
        });
        var opened = new MessageContentItem { Type = "image", MediaId = "shared" };
        var failed = new MessageContentItem { Type = "image", MediaId = "shared", Url = "https://example.org/expired" };
        var open = page.GetFreshMediaUriAsync(opened);
        var retry = page.RefreshMediaAfterDeliveryFailureAsync(failed);
        page.CurrentConversation = new() { Id = "next" };

        const string url = "https://example.org/refreshed";
        response.SetResult(new() { SignedUrl = url, SignedUrlExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5) });

        Assert.Equal(new Uri(url), await open);
        Assert.True(await retry);
        Assert.Equal(url, failed.Url);
        Assert.Equal(opened.UrlExpiresAt, failed.UrlExpiresAt);
        Assert.False(Assert.Single(requests).CanBeCanceled);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClipboardImageIsAddedOnlyToTheOriginalDraft(bool navigate)
    {
        var saved = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        object? Handle(MethodInfo method, object?[]? args) => method.Name switch
        {
            "GetImageFromClipboardAsPngAsync" => Task.FromResult<byte[]?>([1, 2, 3]),
            "SaveImageToTemporaryAsync" => saved.Task,
            _ => InterfaceStub.Empty(method.ReturnType),
        };

        using var page = CreateViewModel(Handle);
        page.CurrentConversation = new() { Id = "original" };
        page.AttachedImages = new(["clip.mp4", "one.png"]);
        var paste = ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)page.AttachImageFromClipboardCommand).ExecuteAsync(null);
        if (navigate)
            page.CurrentConversation = new() { Id = "another" };

        saved.SetResult("pasted.png");
        await paste;
        Assert.Equal<string>(navigate ? ["one.png"] : ["one.png", "pasted.png"], page.PhotoUploads);
        Assert.Single(page.VideoUploads);
    }

    [Fact]
    public void MixedDraftReportsCallThenAudioThenVideoBeforeAttachmentLimits()
    {
        var audio = false;
        var video = false;
        using var page = CreateViewModel((method, args) => method.Name switch
        {
            "SupportsInput" => Equals(args?[1], "audio") ? audio : video,
            "FindModel" => new ModelInfo { InputLimits = new ModelInputLimits { MaxAttachments = 1 } },
            _ => InterfaceStub.Empty(method.ReturnType),
        });
        page.CurrentConversation = new() { Model = "fixture" };
        page.UserInput = "Summarize these clips";
        page.AttachedImages.Add("one.mp4");
        page.AttachedImages.Add("two.wav");
        var idle = page.RealtimeCallStatus;
        page.RealtimeCallStatus = "Ready";
        Assert.Contains("voice call", page.MediaIssue);
        page.RealtimeCallStatus = idle;
        Assert.Contains("audio-capable", page.MediaIssue);
        audio = true;
        Assert.Contains("video-capable", page.MediaIssue);
        video = true;
        Assert.Contains("one attachment", page.MediaIssue);
        Assert.False(page.SendMessageCommand.CanExecute(null));

        page.RemoveDraftUpload("two.wav");
        Assert.Null(page.MediaIssue);
        Assert.True(page.SendMessageCommand.CanExecute(null));
    }

    [Fact]
    public async Task MixedAttachmentsStayInTheOriginalDraftAndRespectTheCombinedCount()
    {
        using var page = CreateViewModel((method, args) => method.Name == "SupportsInput"
            ? Equals(args?[0], "both")
            : InterfaceStub.Empty(method.ReturnType));
        page.CurrentConversation = new() { Id = "chat", Model = "both" };
        page.UserInput = "Keep my caption";
        await page.AddDraftFilesAsync(["one.wav", "two.mp4", "three.png", "four.mp3", "five.m4a"]);
        Assert.Null(page.MediaIssue);
        await Assert.ThrowsAsync<InvalidOperationException>(() => page.AddDraftFilesAsync(["six.wav"]));
        Assert.Equal(5, page.AttachedImages.Count);
        page.CurrentConversation.Model = "unknown";
        Assert.NotNull(page.MediaIssue);
        await page.SendMessage();
        Assert.Equal(5, page.AttachedImages.Count);
        Assert.Equal("Keep my caption", page.UserInput);
        Assert.Equal("three.png", Assert.Single(page.PhotoUploads));
    }

    [Fact]
    public void SavedImagesCountTowardIndividualLimitsBeforeTheCombinedLimit()
    {
        var limits = new ModelInputLimits { MaxAttachments = 1, MaxImages = 1, MaxVideos = 1, MaxAudioFiles = 1 };
        string[] clips = ["audio", "audio", "video", "video"];

        Assert.Equal("Select only one image, including saved images.", ChatMediaAttachment.CountIssue(limits, ["image", .. clips], savedImages: 1));
        Assert.Equal("Select only one video.", ChatMediaAttachment.CountIssue(limits, clips, savedImages: 1));
        Assert.Equal("Select only one audio file.", ChatMediaAttachment.CountIssue(limits, ["audio", "audio"], savedImages: 1));
        Assert.Equal("Select only one attachment for this model.", ChatMediaAttachment.CountIssue(limits, ["audio"], savedImages: 1));
    }

    [Fact]
    public async Task ModelLimitsRevalidateMixedDraftWithoutLosingAnyFiles()
    {
        var next = "videos";
        var roomy = new ModelInputLimits
        {
            MaxAttachments = 7,
            MaxImages = 2,
            MaxVideos = 3,
            MaxAudioFiles = 2,
            MaxInlineBytes = 600,
            MaxAudioDurationSeconds = 10,
        };

        ModelInputLimits? Limits(object? model) => model switch
        {
            "videos" => roomy with { MaxVideos = 2 },
            "images" => roomy with { MaxImages = 1 },
            "audio" => roomy with { MaxAudioFiles = 1 },
            "total" => roomy with { MaxAttachments = 6 },
            "size" => roomy with { MaxInlineBytes = 599 },
            "duration" => roomy with { MaxAudioDurationSeconds = 9 },
            "legacy" => null,
            _ => roomy,
        };

        object? Handle(MethodInfo method, object?[]? args) => method.Name switch
        {
            "SupportsInput" => true,
            "FindModel" => new ModelInfo { InputLimits = Limits(args?[0]) },
            "GetChatFileDetailsAsync" => Task.FromResult(new ChatFileDetails(100,
                args?[0] is string path && path.EndsWith(".wav", StringComparison.Ordinal) ? TimeSpan.FromSeconds(10) : null)),
            "ShowEditChatDialogAsync" => Task.FromResult<ChatSettingsResult?>(new(new() { Model = next })),
            _ => InterfaceStub.Empty(method.ReturnType),
        };

        using var page = CreateViewModel(Handle);
        page.CurrentConversation = new() { Model = "roomy" };
        page.UserInput = "Compare every clip";

        string[] files = ["one.mp4", "two.mp4", "three.mp4", "four.wav", "five.mp3", "six.png"];
        Assert.True(await page.AddDraftFilesAsync(files));
        Assert.True(page.UseImageForEdit(new() { Type = "image", MediaId = "saved" }));
        Assert.Null(page.MediaIssue);

        foreach (var (target, warning) in new[]
        {
            ("videos", "video"), ("images", "image"), ("audio", "audio"), ("total", "6 attachments"),
            ("size", "599"), ("duration", "9 seconds"), ("legacy", "5 attachments"),
        })
        {
            next = target;
            await page.EditChat();

            Assert.Contains(warning, page.MediaIssue);
            Assert.False(page.SendMessageCommand.CanExecute(null));
            Assert.Equal(files, page.AttachedImages);
            Assert.Equal("saved", Assert.Single(page.SavedImageReferences).MediaId);
            Assert.Equal("Compare every clip", page.UserInput);
        }

        next = "roomy";
        await page.EditChat();
        Assert.Null(page.MediaIssue);
        Assert.False(page.UseImageForEdit(new() { Type = "image", MediaId = "extra" }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => page.AddDraftFilesAsync(["extra.wav"]));
        Assert.Equal(files, page.AttachedImages);
    }

    [Fact]
    public async Task PickerRejectsOverflowAsOneBatchAndKeepsTheOriginalDraft()
    {
        string[] picked = Enumerable.Range(1, 6).Select(index => $"clip-{index}.mp4").ToArray();
        using var page = CreateViewModel((method, _) => method.Name switch
        {
            "SupportsInput" => true,
            "FindModel" => new ModelInfo { InputLimits = new() { MaxAttachments = 6 } },
            "ChooseChatFilesAsync" => Task.FromResult<IEnumerable<string>>(picked),
            _ => InterfaceStub.Empty(method.ReturnType),
        });
        page.CurrentConversation = new() { Model = "clips" };

        var picker = Assert.IsAssignableFrom<CommunityToolkit.Mvvm.Input.IAsyncRelayCommand>(page.AttachVideoCommand);
        await picker.ExecuteAsync(null);
        Assert.Equal(picked, page.AttachedImages);

        await picker.ExecuteAsync(null);
        Assert.Equal(picked, page.AttachedImages);
        Assert.Null(page.MediaIssue);
        Assert.Equal("6 of 6 attachments", page.AttachmentSummary);
        Assert.False(page.TryGetRecordingLimits(out _));
    }

    [Fact]
    public async Task ImagePickerAppendsBatchesAndRecorderSeesRemainingInlineBudget()
    {
        var batch = 0;
        using var page = CreateViewModel((method, _) => method.Name switch
        {
            "SupportsInput" => true,
            "FindModel" => new ModelInfo { InputLimits = new() { MaxAttachments = 7, MaxInlineBytes = 1_000_000 } },
            "GetChatFileDetailsAsync" => Task.FromResult(new ChatFileDetails(100_000)),
            "ChooseChatFilesAsync" => Task.FromResult<IEnumerable<string>>(
                Enumerable.Range(1, 3).Select(index => $"photo-{batch}-{index}.png").ToArray()),
            _ => InterfaceStub.Empty(method.ReturnType),
        });
        page.CurrentConversation = new() { Model = "photos" };

        var picker = Assert.IsAssignableFrom<CommunityToolkit.Mvvm.Input.IAsyncRelayCommand>(page.AttachImageCommand);
        await picker.ExecuteAsync(null);
        batch++;
        await picker.ExecuteAsync(null);

        Assert.Equal(6, page.AttachedImages.Count);
        Assert.Equal("photo-0-1.png", page.AttachedImages[0]);
        Assert.Equal("photo-1-3.png", page.AttachedImages[^1]);
        Assert.True(page.TryGetRecordingLimits(out var limits));
        Assert.Equal(400_000, limits?.MaxInlineBytes);
        Assert.Equal(1_000_000, page.InputLimits?.MaxInlineBytes);
    }

    [Fact]
    public async Task ImageOnlyDraftUsesPublishedLimitsAndKeepsLegacyBehavior()
    {
        using var page = CreateViewModel((method, args) => method.Name switch
        {
            "FindModel" when Equals(args?[0], "images") => new ModelInfo { InputLimits = new() { MaxImages = 6 } },
            _ => InterfaceStub.Empty(method.ReturnType),
        });
        page.CurrentConversation = new() { Model = "legacy" };

        string[] photos = Enumerable.Range(0, 7).Select(index => $"photo-{index}.png").ToArray();
        Assert.True(await page.AddDraftFilesAsync(photos));
        Assert.Null(page.MediaIssue);
        page.CurrentConversation.Model = "images";
        Assert.Contains("6 images", page.MediaIssue);
        page.RemoveDraftUpload(photos[0]);
        Assert.Null(page.MediaIssue);
        Assert.False(page.UseImageForEdit(new() { Type = "image", MediaId = "saved" }));
    }

    [Fact]
    public void RemovingOneUploadPreservesTheOtherAttachmentsAndText()
    {
        using var page = CreateViewModel((method, _) => InterfaceStub.Empty(method.ReturnType));
        page.UserInput = "Unsent caption";
        page.AttachedImages = new(["one.png", "clip.mp4", "two.png", "one.png"]);

        page.RemoveDraftUpload("one.png");

        Assert.Equal<string>(["clip.mp4", "two.png", "one.png"], page.AttachedImages);
        Assert.Equal("Unsent caption", page.UserInput);
    }

    [Fact]
    public async Task VideoControlsFollowDraftHistoryAndModelWithoutLeakingHostedPreference()
    {
        var events = new EventAggregator();
        using var drafts = new ChatComposerDraftSession(events);
        var options = new VideoUnderstandingCapabilities
        {
            AllowedExecutionModes = ["client", "server"],
            DefaultExecutionMode = "client",
            HostedFileExpirySeconds = 3600,
            ReviewModes = ["auto", "full", "range"],
        };

        object? Handle(MethodInfo method, object?[]? args) => method.Name switch
        {
            "SupportsInput" => !Equals(args?[0], "text"),
            "FindModel" => new ModelInfo
            {
                VideoUnderstanding = args?[0] switch
                {
                    "legacy" => null,
                    "future" => options with { AllowedExecutionModes = ["remote"], DefaultExecutionMode = "remote" },
                    "partial" => options with { AllowedExecutionModes = null!, ReviewModes = null! },
                    "fixed" => options with { AllowedExecutionModes = ["client"], ReviewModes = ["auto"] },
                    _ => options,
                },
                InputLimits = new ModelInputLimits { MaxInlineBytes = 512, MaxVideoUploadBytes = 100_000_000 },
            },
            "GetChatFileDetailsAsync" => Task.FromResult(new ChatFileDetails(140_000_000,
                VideoBytes: 100_000_000, VideoDuration: TimeSpan.FromSeconds(3800))),
            _ => InterfaceStub.Empty(method.ReturnType),
        };

        using var page = CreateViewModel(Handle, drafts);
        page.CurrentConversation = new() { Model = "choice" };
        Assert.False(page.ShowVideoSettings);
        Assert.Null(page.VideoOptions);
        Assert.True(await page.AddDraftFilesAsync(["scene.mp4"]));
        var preview = Assert.Single(page.MediaUploads);
        Assert.Equal("Preview scene.mp4", preview.PreviewLabel);
        Assert.Equal("Remove scene.mp4", preview.RemoveLabel);
        Assert.Contains("Video · 1:03:20", preview.Description);
        Assert.Null(page.MediaIssue);
        Assert.True(page.ShowVideoSettings);
        Assert.Equal(new VideoUnderstandingOptions { Execution = "client" }, page.VideoOptions);

        page.HostedVideo = true;
        Assert.Equal("server", page.VideoOptions?.Execution);
        Assert.Contains("1 hour", page.VideoProcessingHint);
        page.ChooseVideoReviewCommand.Execute("range");
        Assert.NotNull(page.MediaIssue);
        Assert.False(page.SendMessageCommand.CanExecute(null));

        page.VideoStart = "12.25";
        foreach (var invalid in new[] { "-1", "NaN", "12.25", "12", "abc", "86400.1", "", "1:03:21", "2:60:00", "1::30", "00:30:00:00", "00:70", "NaN:01", "1.5:00:00" })
        {
            page.VideoEnd = invalid;
            Assert.NotNull(page.MediaIssue);
        }

        page.VideoStart = "13:57";
        page.VideoEnd = "13:59";
        Assert.Equal(837, page.VideoOptions?.StartSeconds);
        Assert.Equal(839, page.VideoOptions?.EndSeconds);
        Assert.Contains("837–839 s", page.VideoSettingsLabel);
        page.VideoEnd = "1:03:20";
        Assert.Equal(3800, page.VideoOptions?.EndSeconds);

        page.VideoStart = "12.25";
        page.VideoEnd = "32.5";
        Assert.Null(page.MediaIssue);
        Assert.Equal(new VideoUnderstandingOptions
        {
            Execution = "server", Review = "range", StartSeconds = 12.25, EndSeconds = 32.5,
        }, page.VideoOptions);

        page.CurrentConversation.Model = "fixed";
        Assert.False(page.CanChooseVideoExecution);
        Assert.False(page.CanChooseVideoReview);
        Assert.Equal(new VideoUnderstandingOptions { Execution = "client" }, page.VideoOptions);

        page.CurrentConversation.Model = "text";
        Assert.NotNull(page.MediaIssue);
        Assert.False(page.ShowVideoSettings);
        Assert.Null(page.VideoOptions);

        page.CurrentConversation.Model = "legacy";
        Assert.False(page.ShowVideoSettings);
        Assert.Null(page.VideoOptions);

        foreach (var unsupported in new[] { "future", "partial" })
        {
            page.CurrentConversation.Model = unsupported;
            Assert.NotNull(page.MediaIssue);
            Assert.False(page.SendMessageCommand.CanExecute(null));
            Assert.Null(page.VideoOptions);
        }

        page.CurrentConversation.Model = "choice";
        Assert.Equal(12.25, page.VideoOptions?.StartSeconds);
        page.ChooseVideoReviewCommand.Execute("full");
        Assert.Equal("full", page.VideoOptions?.Review);
        Assert.Null(page.VideoOptions?.StartSeconds);

        Assert.True(await page.AddDraftFilesAsync(["second.mp4"]));
        Assert.False(page.CanChooseVideoReview);
        Assert.Null(page.VideoOptions?.Review);
        page.RemoveDraftUpload("scene.mp4");
        Assert.True(page.ReviewVideoAutomatically);
        page.RemoveDraftUpload("second.mp4");

        using var next = CreateViewModel(Handle, drafts);
        next.CurrentConversation = new() { Model = "choice" };
        next.Messages.Add(new ChatMessageViewModel { Role = "user", Content = [new() { Type = "video", MediaId = "saved" }] });
        Assert.True(next.ShowVideoSettings);
        Assert.False(next.CanChooseVideoReview);
        Assert.Equal("server", next.VideoOptions?.Execution);
        var notified = false;
        next.PropertyChanged += (_, change) => notified |= change.PropertyName == nameof(next.HostedVideo);
        page.HostedVideo = false;
        Assert.True(notified);
        Assert.Equal(new VideoUnderstandingOptions { Execution = "client" }, next.VideoOptions);
        page.HostedVideo = true;

        next.CurrentConversation.Model = "other";
        Assert.Equal("client", next.VideoOptions?.Execution);
        next.CurrentConversation.Model = "choice";
        Assert.Equal("server", next.VideoOptions?.Execution);
        events.PublishLogoutRequested(new());
        Assert.Equal("client", next.VideoOptions?.Execution);
    }

    [Theory]
    [InlineData("client", "server")]
    [InlineData("server", "client")]
    public void VideoTurnsPinTheDisplayedDefaultBeforeTheDeploymentChanges(string displayed, string replacement)
    {
        var model = new ModelInfo
        {
            VideoUnderstanding = new VideoUnderstandingCapabilities
            {
                DefaultExecutionMode = displayed,
                AllowedExecutionModes = ["client", "server"],
                ReviewModes = ["auto"],
            },
        };

        using var page = CreateViewModel((method, _) => method.Name switch
        {
            "SupportsInput" => true,
            "FindModel" => model,
            _ => InterfaceStub.Empty(method.ReturnType),
        });
        page.CurrentConversation = new() { Model = "choice" };
        page.AttachedImages = new(["clip.mp4"]);
        var newClip = page.VideoOptions;

        page.RemoveDraftUpload("clip.mp4");
        Assert.Null(page.VideoOptions);
        page.Messages.Add(new ChatMessageViewModel { Role = "user", Content = [new() { Type = "video", MediaId = "video-id" }] });
        var followUp = page.VideoOptions;

        model.VideoUnderstanding = model.VideoUnderstanding with { DefaultExecutionMode = replacement };
        Assert.Equal(replacement, page.VideoOptions?.Execution);
        Assert.Equal(displayed, newClip?.Execution);
        Assert.Equal(displayed, followUp?.Execution);
    }

    [Fact]
    public async Task ChangingTheProcessingDefaultDuringChatPreparationKeepsTheVideoDraft()
    {
        var model = new ModelInfo
        {
            VideoUnderstanding = new VideoUnderstandingCapabilities
            {
                DefaultExecutionMode = "client",
                AllowedExecutionModes = ["client", "server"],
                ReviewModes = ["auto"],
            },
        };
        string? notice = null;
        object? Handle(MethodInfo method, object?[]? args)
        {
            if (method.Name == "UpdateConversationAsync")
            {
                model.VideoUnderstanding = model.VideoUnderstanding with { DefaultExecutionMode = "server" };
                return Task.FromResult(true);
            }

            if (method.Name == "Display") notice = args?[0] as string;
            return method.Name switch
            {
                "SupportsInput" => true,
                "FindModel" => model,
                "GetChatFileDetailsAsync" => Task.FromResult(new ChatFileDetails(100, VideoBytes: 50)),
                _ => InterfaceStub.Empty(method.ReturnType),
            };
        }

        using var page = CreateViewModel(Handle);
        page.CurrentConversation = ConversationViewModel.FromDto(new()
        {
            Id = "chat", ProjectId = "project", Model = "choice", Title = "New chat",
        });
        page.UserInput = "Review this scene";
        Assert.True(await page.AddDraftFilesAsync(["scene.mp4"]));
        Assert.Equal("client", page.VideoOptions?.Execution);

        await page.SendMessage();

        Assert.Equal("server", page.VideoOptions?.Execution);
        Assert.Contains("Video settings changed", notice);
        Assert.Equal("scene.mp4", Assert.Single(page.AttachedImages));
        Assert.Equal("Review this scene", page.UserInput);
        Assert.Empty(page.Messages);
    }

    [Fact]
    public void MultipartLimitUsesRawFileSizeAndPreservesTheInlineBudgetForOtherFiles()
    {
        var limits = new ModelInputLimits { MaxVideoUploadBytes = 1000 };
        var video = new ChatFileDetails(1358, VideoBytes: 1000);
        Assert.Null(ChatMediaAttachment.FileIssue(limits, 128, [video, new ChatFileDetails(128)]));
        Assert.NotNull(ChatMediaAttachment.FileIssue(limits, 128, [video, new ChatFileDetails(129)]));
        Assert.NotNull(ChatMediaAttachment.FileIssue(limits, 128, [video with { VideoBytes = 1001 }]));
        Assert.NotNull(ChatMediaAttachment.FileIssue(null, 128, [video]));
    }

    [Fact]
    public async Task NewAudioReviewValidatesRangeKeepsTheDraftAndUsesSeparateRecordingLimits()
    {
        var limits = new ModelInputLimits
        {
            MaxAudioUploadBytes = 268435456,
            MaxAudioDurationSeconds = 7200,
            MaxAudioRecordingSeconds = 120,
            AudioSegmentSeconds = 900,
            UploadPartBytes = 8388608,
            MaxInlineBytes = 1,
        };
        var file = new ChatFileDetails(357913969, TimeSpan.FromSeconds(2700), AudioBytes: 268435456);
        object? Handle(MethodInfo method, object?[]? args) => method.Name switch
        {
            "SupportsInput" => true,
            "FindModel" => new ModelInfo { InputLimits = Equals(args?[0], "old") ? null : limits },
            "GetChatFileDetailsAsync" => Task.FromResult(file),
            _ => InterfaceStub.Empty(method.ReturnType),
        };

        using var page = CreateViewModel(Handle);
        page.CurrentConversation = new() { Model = "capable" };
        Assert.True(await page.AddDraftFilesAsync(["long.mp3"]));
        Assert.True(page.CanReviewAudioRange);
        Assert.Contains("15 minutes", page.AudioReviewHint);
        Assert.Contains("cost", page.AudioReviewHint);
        Assert.Contains("cost", page.AudioSegmentWarning);
        Assert.Null(page.AudioOptions);
        Assert.Null(page.MediaIssue);
        Assert.True(page.TryGetRecordingLimits(out var recording));
        Assert.Equal(TimeSpan.FromSeconds(120), ChatMediaAttachment.RecordingLimit(recording));
        Assert.NotNull(ChatMediaAttachment.FileIssue(limits, 1, [file with { AudioBytes = 268435457 }]));
        Assert.NotNull(ChatMediaAttachment.FileIssue(limits, 1, [file with { AudioDuration = TimeSpan.FromSeconds(7201) }]));
        Assert.Equal(TimeSpan.FromSeconds(2), ChatMediaAttachment.RecordingLimit(limits with { MaxAudioUploadBytes = 65024 }));

        page.ReviewAudioRange = true;
        page.AudioStart = "0:04.5";
        page.AudioEnd = "0:12";
        Assert.Equal(4.5, page.AudioOptions?.StartSeconds);
        Assert.Contains("12 s", page.AudioSettingsLabel);
        Assert.Contains("Audio · 45:00", Assert.Single(page.MediaUploads).Description);
        page.RealtimeCallStatus = "Ready";
        Assert.False(page.SupportsAudio);
        Assert.False(page.ShowMediaSettingsAction);
        Assert.NotNull(page.MediaIssue);
        page.RealtimeCallStatus = "Disconnected";
        Assert.True(page.SupportsAudio);
        Assert.Null(page.MediaIssue);

        page.AudioStart = "100.25";
        foreach (var invalid in new[] { "100.25", "0", "-1", "2700.01", "NaN", "abc", "" })
        {
            page.AudioEnd = invalid;
            Assert.NotNull(page.MediaIssue);
            Assert.False(page.SendMessageCommand.CanExecute(null));
        }

        page.AudioEnd = "110.5";
        Assert.Equal(new AudioUnderstandingOptions(100.25, 110.5), page.AudioOptions);
        Assert.Empty(page.AudioSegmentWarning);
        page.CurrentConversation.Model = "old";
        Assert.False(page.ShowAudioSettings);
        Assert.NotNull(page.MediaIssue);
        Assert.Null(page.AudioOptions);
        page.CurrentConversation.Model = "capable";
        Assert.Equal(100.25, page.AudioOptions?.StartSeconds);

        Assert.True(await page.AddDraftFilesAsync(["another.wav"]));
        Assert.False(page.CanReviewAudioRange);
        Assert.Null(page.AudioOptions);
        page.RemoveDraftUpload("long.mp3");
        Assert.True(page.CanReviewAudioRange);
        Assert.False(page.ReviewAudioRange);
    }

    [Fact]
    public async Task HostedLimitsBlockOnlyNewOversizedClipsAndKeepFollowUpsAvailable()
    {
        var model = new ModelInfo
        {
            InputLimits = new ModelInputLimits { MaxVideoUploadBytes = 1073741824, UploadPartBytes = 8388608 },
            VideoUnderstanding = new VideoUnderstandingCapabilities
            {
                AllowedExecutionModes = ["client", "server"],
                DefaultExecutionMode = "client",
                MaxHostedVideoBytes = 500000000,
            },
        };
        using var drafts = new ChatComposerDraftSession(new EventAggregator());
        using var page = CreateViewModel((method, _) => method.Name switch
        {
            "SupportsInput" => true,
            "FindModel" => model,
            "GetChatFileDetailsAsync" => Task.FromResult(new ChatFileDetails(1431655790, VideoBytes: 1073741824)),
            _ => InterfaceStub.Empty(method.ReturnType),
        }, drafts);
        page.CurrentConversation = new() { Model = "choice" };
        Assert.True(await page.AddDraftFilesAsync(["one-gib.mp4"]));
        Assert.Null(page.MediaIssue);
        page.HostedVideo = true;
        Assert.True(page.HostedVideo);
        Assert.Contains("500 MB", page.MediaIssue);
        Assert.False(page.SendMessageCommand.CanExecute(null));
        page.RemoveDraftUpload("one-gib.mp4");
        Assert.Null(page.MediaIssue);

        page.Messages.Add(new ChatMessageViewModel
        {
            Role = "user",
            Content = [new() { Type = "video", MediaId = "saved", FileSize = 500000001 }],
        });
        page.UserInput = "Summarize the earlier findings.";
        Assert.Null(page.MediaIssue);
        Assert.True(page.SendMessageCommand.CanExecute(null));
        Assert.Equal("server", page.VideoOptions?.Execution);
        Assert.Contains("earlier messages are skipped", page.VideoProcessingHint);
        page.HostedVideo = false;
        Assert.Null(page.MediaIssue);
    }

    [Theory]
    [InlineData("server", "client")]
    [InlineData("client", "server")]
    public void FollowUpsHonorTheSavedProcessingChoiceForUnloadedVideoHistory(string fallback, string preference)
    {
        var modes = new VideoUnderstandingCapabilities
        {
            DefaultExecutionMode = fallback,
            AllowedExecutionModes = ["client", "server"],
            ReviewModes = ["auto", "range"],
        };
        var model = new ModelInfo { VideoUnderstanding = modes };
        using var drafts = new ChatComposerDraftSession(new EventAggregator());
        using var page = CreateViewModel((method, args) => method.Name switch
        {
            "SupportsInput" => !Equals(args?[0], "text"),
            "FindModel" => model,
            _ => InterfaceStub.Empty(method.ReturnType),
        }, drafts);
        page.CurrentConversation = new() { Id = "history", Model = "choice" };
        page.Messages.Add(new ChatMessageViewModel { Role = "user", Content = [new() { Type = "text", Text = "Continue" }] });
        Assert.False(page.ShowVideoSettings);
        Assert.Null(page.VideoOptions);

        drafts.SetVideoExecution("choice", preference);
        Assert.Equal(new VideoUnderstandingOptions { Execution = preference, Review = "auto" }, page.VideoOptions);
        page.CurrentConversation.Model = "other";
        Assert.Null(page.VideoOptions);
        page.CurrentConversation.Model = "text";
        drafts.SetVideoExecution("text", preference);
        Assert.Null(page.VideoOptions);

        page.CurrentConversation.Model = "choice";
        model.VideoUnderstanding = modes with { AllowedExecutionModes = [fallback] };
        Assert.Null(page.VideoOptions);
        model.VideoUnderstanding = modes with { ReviewModes = [] };
        Assert.Equal(new VideoUnderstandingOptions { Execution = preference }, page.VideoOptions);
        model.VideoUnderstanding = null;
        Assert.Null(page.VideoOptions);
    }

    [Fact]
    public async Task RefreshingTheCatalogPreservesUserChoicesInTheSettingsDialog()
    {
        var refresh = new TaskCompletionSource<List<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var drafts = new ChatComposerDraftSession(new EventAggregator());
        var models = DispatchProxy.Create<IModelManagerService, InterfaceStub>();
        ((InterfaceStub)models).Handler = (method, _) => method.Name switch
        {
            "FetchModelsFromApi" => refresh.Task,
            "FindModel" => new ModelInfo
            {
                SupportsFastMode = true,
                VideoUnderstanding = new() { AllowedExecutionModes = ["client", "server"], DefaultExecutionMode = "client" },
            },
            _ => InterfaceStub.Empty(method.ReturnType),
        };
        var settings = new EditChatDialogViewModel(models, null!, null!, drafts)
        {
            CurrentChat = new ConversationDto { Model = "choice" },
        };

        var pending = settings.RefreshModelsAsync();
        settings.HostedVideo = true;
        settings.FastMode = true;
        refresh.SetResult(["choice"]);
        await pending;

        Assert.True(settings.HostedVideo);
        Assert.True(settings.FastMode);
        Assert.Null(drafts.GetVideoExecution("choice"));
        Assert.False(drafts.UsesFastMode("choice"));
        var result = settings.GetResult();
        Assert.Null(drafts.GetVideoExecution("choice"));
        result!.ApplyModelOptions!.Invoke();
        Assert.Equal("server", drafts.GetVideoExecution("choice"));
        Assert.True(drafts.UsesFastMode("choice"));
    }

    [Fact]
    public void FastModeIsOptInPerModelAndOnlyPersistsAfterSavingUntilLogout()
    {
        var events = new EventAggregator();
        using var drafts = new ChatComposerDraftSession(events);
        object? Handle(MethodInfo method, object?[]? args) => method.Name == "FindModel"
            ? new ModelInfo { SupportsFastMode = Equals(args?[0], "fast") }
            : InterfaceStub.Empty(method.ReturnType);
        var models = DispatchProxy.Create<IModelManagerService, InterfaceStub>();
        ((InterfaceStub)models).Handler = Handle;

        using var page = CreateViewModel(Handle, drafts);
        page.CurrentConversation = new() { Model = "fast" };
        var settings = new EditChatDialogViewModel(models, null!, null!, drafts)
        {
            CurrentChat = new ConversationDto { Model = "fast" },
        };
        Assert.True(settings.SupportsFastMode);
        Assert.False(settings.FastMode);
        settings.FastMode = true;
        Assert.False(page.FastModeEnabled);
        var result = settings.GetResult();
        result!.ApplyModelOptions!.Invoke();
        Assert.True(page.FastModeEnabled);

        settings.SelectedModel = "regular";
        Assert.False(settings.SupportsFastMode);
        Assert.False(settings.FastMode);
        page.CurrentConversation.Model = "regular";
        Assert.False(page.FastModeEnabled);
        page.CurrentConversation.Model = "fast";
        Assert.True(page.FastModeEnabled);
        events.PublishLogoutRequested(new());
        Assert.False(page.FastModeEnabled);
        result.ApplyModelOptions.Invoke();
        Assert.False(page.FastModeEnabled);
    }

    private static ChatPageViewModel CreateViewModel(Func<MethodInfo, object?[]?, object?> handle,
        ChatComposerDraftSession? drafts = null, ChatIdentity? identity = null)
    {
        var constructor = typeof(ChatPageViewModel).GetConstructors().Single();
        var dependencies = constructor.GetParameters().Select(parameter =>
        {
            if (parameter.ParameterType == typeof(ChatComposerDraftSession)) return drafts;
            if (parameter.ParameterType == typeof(IGaiaTokenProvider)) return identity;
            if (!parameter.ParameterType.IsInterface) return null;
            var proxy = DispatchProxy.Create(parameter.ParameterType, typeof(InterfaceStub));
            ((InterfaceStub)proxy).Handler = handle;
            return proxy;
        }).ToArray();
        return (ChatPageViewModel)constructor.Invoke(dependencies);
    }

    // Constructor dependencies are inert interfaces, not an alternate implementation of
    // the production draft/settings workflow exercised above. No backend, token or UI.
    public class InterfaceStub : DispatchProxy
    {
        public Func<MethodInfo, object?[]?, object?> Handler { get; set; } = (method, _) => Empty(method.ReturnType);
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Handler(targetMethod!, args);
        public static object? Empty(Type type)
        {
            if (type == typeof(Task)) return Task.CompletedTask;
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
                return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(type.GetGenericArguments()[0])
                    .Invoke(null, [Empty(type.GetGenericArguments()[0])]);
            return type.IsValueType && type != typeof(void) ? Activator.CreateInstance(type) : null;
        }
    }
}
