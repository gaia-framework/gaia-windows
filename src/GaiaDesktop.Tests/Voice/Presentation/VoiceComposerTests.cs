using System.Collections.ObjectModel;
using System.Reflection;
using System.Text.Json;
using Gaia.Sdk.Contracts.Services.Voice;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Chat;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Pages;

namespace GaiaDesktop.Tests;

public sealed class VoiceComposerTests
{
    [Theory]
    [InlineData("", false)]
    [InlineData("What is in this image?", false)]
    [InlineData("Keep this draft", true)]
    public async Task ExistingChatComposerRoutesImagesToLiveAndClearsOnlyConfirmedInput(string text, bool fail)
    {
        var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var acknowledgment = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string? receivedText = null;
        IReadOnlyList<string>? receivedImages = null;
        var normalRuns = 0;
        object? Handle(MethodInfo method, object?[]? args)
        {
            if (method.Name == "RunOnUIThreadAsync")
            {
                ((Action)args![0]!)();

                return Task.CompletedTask;
            }

            if (method.Name == "ConvertImageToDataUrl")
                return Task.FromResult("data:image/png;base64,AQID");

            if (method.Name == "CreateViewModelFromDto")
                return new ChatMessageViewModel((ChatMessageDto)args![0]!);

            if (method.Name == "GetMessagesByConversationIdAsync")
                return Task.FromResult(new List<ChatMessage> { new() { Id = "confirmed-message", ConversationId = "conversation", Role = "user", Content = [new() { Type = "text", Text = text }, new() { Type = "image", MediaId = "uploaded-media", Url = "https://fixture.invalid/image" }] } });

            if (method.Name == "UploadImageAsync")
                return Task.FromResult("uploaded-media");

            if (method.Name is "SendMessageAsync" or "SendMessageStreamAsync")
                normalRuns++;

            return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
        }

        object Stub(Type contract)
        {
            var proxy = DispatchProxy.Create(contract, typeof(ChatImageDraftSettingsTests.InterfaceStub));
            ((ChatImageDraftSettingsTests.InterfaceStub)proxy).Handler = Handle;

            return proxy;
        }

        var constructor = typeof(ChatPageViewModel).GetConstructors().Single();
        using var page = (ChatPageViewModel)constructor.Invoke(constructor.GetParameters().Select(p => p.ParameterType.IsInterface ? Stub(p.ParameterType) : null).ToArray());
        var session = (ILiveVoiceSession)Stub(typeof(ILiveVoiceSession));
        ((ChatImageDraftSettingsTests.InterfaceStub)session).Handler = (method, args) =>
        {
            if (method.Name == "SendInputAsync")
            {
                receivedText = (string)args![0]!;
                receivedImages = (IReadOnlyList<string>)args[1]!;
                sent.SetResult();

                return acknowledgment.Task;
            }

            return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
        };
        page.CurrentConversation = new()
        {
            Id = "conversation"
        };
        page.LiveCall.Begin(session);
        await page.LiveCall.ApplyAsync(JsonSerializer.SerializeToElement(new { type = "voice.session.ready", sessionId = "session", conversationId = "conversation", payload = new { recording = new { allowed = false } } }));

        var field = typeof(ChatPageViewModel).GetField("_realtimeVoiceSession", BindingFlags.Instance | BindingFlags.NonPublic)!;
        field.SetValue(page, session);

        try
        {
            page.UserInput = text;
            page.AttachedImages = new ObservableCollection<string>(["fixture.png"]);

            var submitting = page.SendMessage();
            await sent.Task.WaitAsync(TimeSpan.FromSeconds(3));

            Assert.Equal(text, receivedText);
            Assert.Equal<string>(["uploaded-media"], receivedImages!);
            Assert.Single(page.AttachedImages);
            Assert.Equal(text, page.UserInput);
            Assert.Equal(0, normalRuns);

            if (fail)
                acknowledgment.SetException(new IOException("Delivery uncertain"));
            else
                acknowledgment.SetResult();

            await submitting;

            Assert.Equal(fail ? text : "", page.UserInput);
            Assert.Equal(fail ? 1 : 0, page.AttachedImages.Count);
            Assert.Equal(fail ? 0 : 1, page.TimelineMessages.Count);

            if (!fail)
                Assert.Equal("uploaded-media", page.TimelineMessages[0].Content.Single(item => item.Type == "image").MediaId);
        }
        finally
        {
            field.SetValue(page, null);
        }
    }
}
