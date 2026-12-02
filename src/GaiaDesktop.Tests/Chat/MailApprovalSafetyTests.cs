using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Voice;
using System.Text.Json;

namespace GaiaDesktop.Tests;

public sealed class MailApprovalSafetyTests
{
    [Theory]
    [InlineData("gmail_send")]
    [InlineData("outlook_send")]
    public async Task MailDigestRequiresExactlyLowercaseSha256(string toolName)
    {
        foreach (var digest in new[] { "not-a-digest", new string('a', 63), new string('a', 65), new string('A', 64), new string('g', 64) })
        {
            var payload = Payload();
            payload["digest"] = digest;
            var call = new RunApprovalGatedToolCallDto { ToolName = toolName, RequestedPayloadPreview = JsonSerializer.SerializeToElement(payload) };
            var model = new ToolApprovalMessageViewModel("run", new PendingRunApprovalDto { GatedToolCalls = [call] }, 1);
            var decisions = new List<string>();
            model.ConfigureActions((_, decision) =>
            {
                decisions.Add(decision);

                return Task.CompletedTask;
            }, _ => { });

            Assert.False(model.CanApproveDecision);
            Assert.NotNull(new VoiceApprovalCallViewModel(call).ApprovalError);

            await ((IAsyncRelayCommand)model.ApproveCommand).ExecuteAsync(null);

            Assert.Empty(decisions);

            await ((IAsyncRelayCommand)model.RejectCommand).ExecuteAsync(null);

            Assert.Equal(["reject"], decisions);
        }
    }

    [Theory]
    [InlineData("gmail_send")]
    [InlineData("outlook_send")]
    public async Task MissingOrIncompleteFrozenPreviewBlocksApproveButAllowsReject(string toolName)
    {
        foreach (var invalid in new[] { "missing", "nonobject", "senderAccount", "providerAccountId", "digest", "to", "cc", "bcc", "subject", "body", "attachments", "attachment-size" })
        {
            var payload = Payload();

            payload.Remove(invalid);

            if (invalid == "senderAccount")
                payload[invalid] = new
                {
                    providerAccountId = "another-account",
                    email = "sender@example.test"
                };

            if (invalid == "to")
                payload[invalid] = Array.Empty<string>();

            if (invalid == "attachment-size")
                payload["attachments"] = new[] { new { downloadId = "file", name = "file.txt", mimeType = "text/plain", sha256 = "hash", size = "not-a-number" } };

            var call = new RunApprovalGatedToolCallDto
            {
                ToolName = toolName,
                RequestedPayloadPreview = invalid == "missing" ? null : invalid == "nonobject"
                    ? JsonSerializer.SerializeToElement("not a preview") : JsonSerializer.SerializeToElement(payload),
                DisplayArguments = new() { Value = JsonSerializer.SerializeToElement(new { body = "SHORT_FALLBACK_NOT_FROZEN" }) },
            };
            var model = new ToolApprovalMessageViewModel("run", new PendingRunApprovalDto { GatedToolCalls = [call] }, 1);
            var decisions = new List<string>();

            model.ConfigureActions((_, decision) =>
            {
                decisions.Add(decision);

                return Task.CompletedTask;
            }, _ => { });

            Assert.False(model.CanApproveDecision, invalid);
            Assert.True(model.CanSubmitDecision);
            Assert.Contains("frozen email preview", model.DecisionSummary);

            var voice = new VoiceApprovalCallViewModel(call);

            Assert.NotNull(voice.ApprovalError);
            Assert.DoesNotContain("SHORT_FALLBACK_NOT_FROZEN", voice.ArgumentsJson);

            if (model.GatedToolCalls[0].Arguments is { } arguments)
                Assert.DoesNotContain("SHORT_FALLBACK_NOT_FROZEN", arguments.JsonDetails);

            await ((IAsyncRelayCommand)model.ApproveCommand).ExecuteAsync(null);

            Assert.Empty(decisions);

            await ((IAsyncRelayCommand)model.RejectCommand).ExecuteAsync(null);

            Assert.Equal(["reject"], decisions);
        }
    }

    [Theory]
    [InlineData("gmail_send")]
    [InlineData("outlook_send")]
    public async Task CompleteFrozenPreviewAllowsApprovalAndRetainsEveryRecipient(string toolName)
    {
        var call = new RunApprovalGatedToolCallDto { ToolName = toolName, RequestedPayloadPreview = JsonSerializer.SerializeToElement(Payload()) };
        var model = new ToolApprovalMessageViewModel("run", new PendingRunApprovalDto { GatedToolCalls = [call] }, 1);
        var decisions = new List<string>();

        model.ConfigureActions((_, decision) =>
        {
            decisions.Add(decision);

            return Task.CompletedTask;
        }, _ => { });

        Assert.True(model.CanApproveDecision);
        Assert.Null(new VoiceApprovalCallViewModel(call).ApprovalError);
        Assert.Contains("private@example.test", model.GatedToolCalls[0].Arguments!.JsonDetails);

        await ((IAsyncRelayCommand)model.ApproveCommand).ExecuteAsync(null);

        Assert.Equal(["approve"], decisions);
    }

    private static Dictionary<string, object> Payload() => new()
    {
        ["providerAccountId"] = "account",
        ["senderAccount"] = new
        {
            providerAccountId = "account",
            email = "sender@example.test"
        },
        ["to"] = new[] { "recipient@example.test" },
        ["cc"] = Array.Empty<string>(),
        ["bcc"] = new[] { "private@example.test" },
        ["subject"] = "Synthetic subject",
        ["body"] = "Synthetic body",
        ["attachments"] = Array.Empty<object>(),
        ["digest"] = new string('a', 64),
    };
}
