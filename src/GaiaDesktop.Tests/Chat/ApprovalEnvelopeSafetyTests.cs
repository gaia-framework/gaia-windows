using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.ViewModels;
using System.Text.Json;

namespace GaiaDesktop.Tests;

public sealed class ApprovalEnvelopeSafetyTests
{
    public static TheoryData<string> MalformedEnvelopes => new()
    {
        "{}",
        "{\"gatedToolCalls\":null}",
        "{\"gatedToolCalls\":[]}",
        "{\"gatedToolCalls\":[null]}",
        "{\"gatedToolCalls\":[{}]}",
        "{\"gatedToolCalls\":[{\"toolName\":null}]}",
        "{\"gatedToolCalls\":[{\"toolName\":\"\"}]}",
        "{\"gatedToolCalls\":[{\"toolName\":\"  \\t\"}]}",
        "{\"gatedToolCalls\":[{\"toolName\":\" gmail_send\"}]}",
        "{\"gatedToolCalls\":[{\"toolName\":\"google_calendar_create \"}]}",
        "{\"gatedToolCalls\":[{\"value\":{\"toolName\":\"gmail_send\"}}]}",
        "{\"gatedToolCalls\":[{\"toolName\":\"harmless_test\"},null]}",
    };

    [Theory]
    [MemberData(nameof(MalformedEnvelopes))]
    public async Task MalformedOuterEnvelopeCannotApproveButCanReject(string json)
    {
        var approval = JsonSerializer.Deserialize<PendingRunApprovalDto>(json, GaiaJson.Options)!;
        var model = new ToolApprovalMessageViewModel("run", approval, 1);
        var decisions = new List<string>();
        model.ConfigureActions((_, decision) =>
        {
            decisions.Add(decision);

            return Task.CompletedTask;
        }, _ => { });

        Assert.False(model.CanApproveDecision);
        Assert.True(model.CanSubmitDecision);
        Assert.Contains("approval", model.DecisionSummary);

        await ((IAsyncRelayCommand)model.ApproveCommand).ExecuteAsync(null);

        Assert.Empty(decisions);

        await ((IAsyncRelayCommand)model.RejectCommand).ExecuteAsync(null);

        Assert.Equal(["reject"], decisions);
    }

    [Theory]
    [InlineData("{\"gatedToolCalls\":{\"calls\":[]}}")]
    [InlineData("{\"gatedToolCalls\":[7]}")]
    [InlineData("{\"gatedToolCalls\":[[]]}")]
    [InlineData("{\"gatedToolCalls\":[\"gmail_send\"]}")]
    [InlineData("{\"gatedToolCalls\":[{\"toolName\":7}]}")]
    public void NonobjectCallsAndNonstringIdentitiesAreRejectedByTheDecoder(string json)
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PendingRunApprovalDto>(json, GaiaJson.Options));
    }

    [Fact]
    public async Task NamedGenericToolKeepsItsExistingApprovalPath()
    {
        var approval = new PendingRunApprovalDto { GatedToolCalls = [new() { ToolName = "harmless_test" }] };
        var model = new ToolApprovalMessageViewModel("run", approval, 1);
        var decisions = new List<string>();
        model.ConfigureActions((_, decision) =>
        {
            decisions.Add(decision);

            return Task.CompletedTask;
        }, _ => { });

        Assert.True(model.CanApproveDecision);

        await ((IAsyncRelayCommand)model.ApproveCommand).ExecuteAsync(null);

        Assert.Equal(["approve"], decisions);
    }
}
