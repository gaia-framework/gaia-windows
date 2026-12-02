using System.Collections.ObjectModel;
using System.Reflection;
using GaiaDesktop.Shared.ViewModels.Pages;

namespace GaiaDesktop.Tests;

public sealed class ChatImagePickerTests
{
    [Theory]
    [InlineData("cancel")]
    [InlineData("failure")]
    [InlineData("navigation")]
    public async Task PickerCannotLoseDraftOrAttachToAnotherConversation(string outcome)
    {
        var selected = new TaskCompletionSource<IEnumerable<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        object Stub(Type contract)
        {
            var proxy = DispatchProxy.Create(contract, typeof(ChatImageDraftSettingsTests.InterfaceStub));
            ((ChatImageDraftSettingsTests.InterfaceStub)proxy).Handler = (method, args) =>
            {
                if (method.Name == "ChooseImagesAsync")
                    return selected.Task;

                return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
            };

            return proxy;
        }

        var constructor = typeof(ChatPageViewModel).GetConstructors().Single();
        using var page = (ChatPageViewModel)constructor.Invoke(constructor.GetParameters().Select(p => p.ParameterType.IsInterface ? Stub(p.ParameterType) : null).ToArray());
        page.CurrentConversation = new()
        {
            Id = "original"
        };
        page.AttachedImages = new ObservableCollection<string>(["draft.png"]);

        var picking = ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)page.AttachImageCommand).ExecuteAsync(null);

        if (outcome == "navigation")
        {
            page.CurrentConversation = new()
            {
                Id = "another"
            };
            page.AttachedImages = new(["other-draft.png"]);
        }

        if (outcome == "failure")
            selected.SetException(new InvalidOperationException("Picker unavailable"));
        else
            selected.SetResult(outcome == "cancel" ? [] : ["selected.png"]);

        await picking;

        Assert.Equal<string>([outcome == "navigation" ? "other-draft.png" : "draft.png"], page.AttachedImages);
    }
}
