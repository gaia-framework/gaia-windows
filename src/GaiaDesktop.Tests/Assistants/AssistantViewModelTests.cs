using Gaia.Sdk.Contracts;
using Gaia.Sdk.Contracts.Dto.Subagents;
using Gaia.Sdk.Contracts.Models.Assistants;
using GaiaDesktop.Shared.ViewModels;

namespace GaiaDesktop.Tests;

public sealed class AssistantViewModelTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public void EditingListedAssistantPreservesDelegation(bool? enabled)
    {
        var assistant = new Assistant { Id = "assistant", Delegation = enabled.HasValue ? new DelegationSettings { Enabled = enabled.Value } : null };
        var viewModel = new AssistantViewModel(assistant);
        viewModel.Name = "Renamed";
        var editInput = viewModel.ToAssistant();
        Assert.Equal(enabled, editInput.Delegation?.Enabled);
        Assert.Equal("Renamed", editInput.Name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public void SavedAssistantReplacesDelegationProjection(bool? enabled)
    {
        var viewModel = new AssistantViewModel(new Assistant { Delegation = new() { Enabled = true } });
        viewModel.UpdateFromAssistant(new Assistant { Delegation = enabled.HasValue ? new DelegationSettings { Enabled = enabled.Value } : null });
        Assert.Equal(enabled, viewModel.ToAssistant().Delegation?.Enabled);
    }
}
