using System.Reflection;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Conversations;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Services.Events;

namespace GaiaDesktop.Tests;

public sealed class ChatImageDraftSettingsTests
{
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

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    public async Task ModelSettingsPreserveTheDraftAndOnlyUpdatePersistedConversations(bool saved, bool updateSucceeded, bool cancel)
    {
        var updates = 0;
        var executions = 0;
        var originalId = saved ? "saved-conversation" : null;
        object? Handle(MethodInfo method, object?[]? args)
        {
            if (method.Name == "ShowEditChatDialogAsync")
                return Task.FromResult<ConversationDto?>(cancel ? null : new ConversationDto
                {
                    Id = originalId!, Model = "native-image-model", Title = "Draft title", Instructions = "Keep these instructions",
                });
            if (method.Name == "UpdateConversationAsync") { updates++; return Task.FromResult(updateSucceeded); }
            if (method.Name.StartsWith("SendMessage", StringComparison.Ordinal)
                || method.Name.StartsWith("ContinueRun", StringComparison.Ordinal)
                || method.Name.StartsWith("CreateConversation", StringComparison.Ordinal)) executions++;
            return InterfaceStub.Empty(method.ReturnType);
        }
        var constructor = typeof(ChatPageViewModel).GetConstructors().Single();
        var dependencies = constructor.GetParameters().Select(parameter =>
        {
            if (!parameter.ParameterType.IsInterface) return null;
            var proxy = DispatchProxy.Create(parameter.ParameterType, typeof(InterfaceStub));
            ((InterfaceStub)proxy).Handler = Handle;
            return proxy;
        }).ToArray();
        using var model = (ChatPageViewModel)constructor.Invoke(dependencies);
        model.CurrentConversation = new ConversationViewModel { Id = originalId, Model = "original-model", Title = "Original" };
        model.UserInput = "Change only this selected image";
        Assert.True(model.UseImageForEdit(new MessageContentItem { Type = "image", MediaId = "saved-image",
            Url = "https://fixture.invalid/image?signature=private", UrlExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5) }));
        await model.EditChat();
        Assert.Equal(saved && !cancel ? 1 : 0, updates);
        Assert.Equal(0, executions);
        Assert.Equal(!cancel && (!saved || updateSucceeded) ? "native-image-model" : "original-model", model.CurrentConversation.Model);
        Assert.Equal(originalId, model.CurrentConversation.Id);
        Assert.Equal("Change only this selected image", model.UserInput);
        Assert.Equal("saved-image", Assert.Single(model.SavedImageReferences).MediaId);
        Assert.Null(Assert.Single(model.SavedImageReferences).Url);
        Assert.Null(Assert.Single(model.SavedImageReferences).UrlExpiresAt);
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
