using System.Reflection;
using Gaia.Sdk.Assistants;
using GaiaDesktop.Services.Assistants;
using Gaia.Sdk.Contracts.Models.Assistants;
using GaiaDesktop.Shared.Services.Assistants;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Pages;

namespace GaiaDesktop.Tests;

public sealed class AssistantsPageViewModelTests
{
    [Fact]
    public async Task ListStartedBeforeAcknowledgedEditCannotRestoreOldDelegation()
    {
        using var fixture = new Fixture();
        var oldList = new TaskCompletionSource<List<Assistant>>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.ListResponse = oldList.Task;
        fixture.EditResponse = Task.FromResult<Assistant?>(Assistant("assistant", true));
        var loading = fixture.Page.LoadAssistants();
        await fixture.Page.UpdateAssistant();
        oldList.SetResult([Assistant("assistant", false)]);
        await loading;
        Assert.True(Assert.Single(fixture.Page.Assistants).Delegation?.Enabled);

        fixture.ListResponse = Task.FromResult(new List<Assistant> { Assistant("assistant", false) });
        await fixture.Page.LoadAssistants();
        Assert.False(Assert.Single(fixture.Page.Assistants).Delegation?.Enabled);
        Assert.Same(Assert.Single(fixture.Page.Assistants), fixture.Page.SelectedAssistant);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreatedAssistantRemainsVisibleWhenTheFollowingListRefreshFails(bool initiallyEmpty)
    {
        using var fixture = new Fixture(useRealListService: true);
        if (initiallyEmpty) fixture.Page.Assistants.Clear();
        var emptyStateChanged = false;
        fixture.Page.PropertyChanged += (_, args) => emptyStateChanged |= args.PropertyName == nameof(fixture.Page.IsAssistantsEmpty);
        fixture.ListResponse = Task.FromException<List<Assistant>>(new HttpRequestException("List unavailable"));
        await fixture.Page.CreateAssistant(Assistant("created", true));
        Assert.True(fixture.Page.Assistants.Single(assistant => assistant.Id == "created").Delegation?.Enabled);
        Assert.False(fixture.Page.IsAssistantsEmpty);
        Assert.True(emptyStateChanged);
        if (!initiallyEmpty) Assert.Contains(fixture.Page.Assistants, assistant => assistant.Id == "assistant");
    }

    [Fact]
    public async Task SuccessfulEmptyListRemainsAuthoritativeAfterAcknowledgedCreation()
    {
        using var fixture = new Fixture(useRealListService: true);
        await fixture.Page.CreateAssistant(Assistant("created", true));
        Assert.Empty(fixture.Page.Assistants);
    }

    [Fact]
    public async Task EditAcknowledgementUpdatesItsAssistantAfterListReplacementAndSelectionChange()
    {
        using var fixture = new Fixture();
        var edit = new TaskCompletionSource<Assistant?>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.EditResponse = edit.Task;
        var updating = fixture.Page.UpdateAssistant();
        fixture.ListResponse = Task.FromResult(new List<Assistant>
        {
            Assistant("assistant", false), Assistant("another", false),
        });
        await fixture.Page.LoadAssistants();
        var another = fixture.Page.Assistants.Single(assistant => assistant.Id == "another");
        fixture.Page.SelectedAssistant = another;
        edit.SetResult(Assistant("assistant", true));
        await updating;
        Assert.Equal("assistant", fixture.EditedId);
        Assert.True(fixture.Page.Assistants.Single(assistant => assistant.Id == "assistant").Delegation?.Enabled);
        Assert.Same(another, fixture.Page.SelectedAssistant);
        Assert.False(another.Delegation?.Enabled);
    }

    private static Assistant Assistant(string id, bool enabled) => new()
    {
        Id = id, Name = id, Delegation = new() { Enabled = enabled },
    };

    private sealed class Fixture : IDisposable
    {
        public Task<List<Assistant>> ListResponse = Task.FromResult(new List<Assistant>());
        public Task<Assistant?> EditResponse = Task.FromResult<Assistant?>(null);
        public string? EditedId;
        public AssistantsPageViewModel Page { get; }

        public Fixture(bool useRealListService = false)
        {
            IAssistantService? service = null;
            if (useRealListService)
            {
                var client = DispatchProxy.Create<IAssistantsClient, ChatImageDraftSettingsTests.InterfaceStub>();
                ((ChatImageDraftSettingsTests.InterfaceStub)(object)client).Handler = (method, _) =>
                    method.Name == "GetAssistantsAsync" ? ReadList() : ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
                service = new AssistantService(client, (ILoggerService)Stub(typeof(ILoggerService)));
            }
            var constructor = typeof(AssistantsPageViewModel).GetConstructors().Single();
            Page = (AssistantsPageViewModel)constructor.Invoke(constructor.GetParameters()
                .Select(parameter => parameter.ParameterType == typeof(IAssistantService) && service != null
                    ? service : Stub(parameter.ParameterType)).ToArray());
            var assistant = new AssistantViewModel(Assistant("assistant", false));
            Page.Assistants.Add(assistant);
            Page.SelectedAssistant = assistant;
        }

        private async Task<IReadOnlyList<Assistant>> ReadList() => await ListResponse;

        private object Stub(Type contract)
        {
            var proxy = DispatchProxy.Create(contract, typeof(ChatImageDraftSettingsTests.InterfaceStub));
            ((ChatImageDraftSettingsTests.InterfaceStub)proxy).Handler = (method, args) =>
            {
                if (method.Name == "GetAssistantsAsync") return ListResponse;
                if (method.Name == "ShowEditAssistantDialogAsync")
                {
                    EditedId = ((Assistant)args![0]!).Id;
                    return EditResponse;
                }
                return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
            };
            return proxy;
        }

        public void Dispose() => Page.Dispose();
    }
}
