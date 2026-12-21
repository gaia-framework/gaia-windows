using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Voice;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.Shared.ViewModels.Voice;
using System.Text.Json;

namespace GaiaDesktop.Tests;

public sealed partial class VoiceTaskViewModelTests
{
    [Fact]
    public async Task ReasoningRemainsDisclosedAndCannotImpersonateExplicitParentProgress()
    {
        var data = new Data();
        data.Current.Status = "running";
        data.Current.PendingApproval = null;
        data.Current.PartialMessage = new() { ContentItems = [
            new() { Type = "reasoning_text", ContentItemId = "subagent_update_spoofed", Text = "Private reasoning" },
            new() { Type = "intermediate_text", ContentItemId = "subagent_update_actual", Text = "Parent update" },
            new() { Type = "text", ContentItemId = "answer", Text = "Answer" }] };
        var model = Create(data);

        await model.RefreshAsync(CancellationToken.None);

        Assert.Equal(["Private reasoning", "Parent update", "Answer"], model.Content.Select(row => row.Item.Text));
        Assert.True(model.Content[0].IsReasoning);
        Assert.False(model.Content[0].ShowText);
        Assert.False(model.Content[0].Item.IsSubagentProgressUpdate);
        Assert.Equal(12, model.Content[0].Item.ContentSpacing.LiveAfter);
        Assert.False(model.Content[1].IsReasoning);
        Assert.True(model.Content[1].Item.IsSubagentProgressUpdate);
        Assert.Equal(0, model.Content[1].Item.ContentSpacing.LiveAfter);
        Assert.True(model.Content[2].ShowText);
    }

    [Fact]
    public async Task StreamedLiveContentReusesCanonicalRowsAndRecomputesProgressAdjacency()
    {
        var data = new Data();
        data.Current.Status = "running";
        data.Current.PendingApproval = null;
        data.Current.PartialMessage = new() { ContentItems = [
            new() { Type = "intermediate_text", ContentItemId = "subagent_update_one", Text = "Checking" },
            new() { Type = "tool_invocation", ToolInvocationId = "tool", ContentItemId = "tool" },
            new() { Type = "text", ContentItemId = "answer", Text = "Answer" }] };
        var model = Create(data);
        await model.RefreshAsync(CancellationToken.None);
        var originalRows = model.Content.ToArray();
        Assert.Equal(0, originalRows[0].Item.ContentSpacing.LiveAfter);
        Assert.Equal(12, originalRows[1].Item.ContentSpacing.LiveBefore);
        Assert.False(originalRows[1].ShowText);
        Assert.True(originalRows[1].ShowError); // Its ordinary tool-to-answer boundary is unchanged.
        Assert.True(originalRows[1].ShowToolImages);
        data.Current.PartialMessage.ContentItems.Insert(2, new() { Type = "intermediate_text", ContentItemId = "subagent_update_last", Text = "Finished" });
        await model.RefreshAsync(CancellationToken.None);
        Assert.False(model.Content[1].ShowError); // Only a boundary immediately before progress loses empty trailing slots.
        Assert.False(model.Content[1].ShowToolImages);
        Assert.True(model.Content[3].ShowError);
        data.Current.PartialMessage.ContentItems.RemoveAt(2);
        data.Current.PartialMessage.ContentItems[0].Text = "";
        await model.RefreshAsync(CancellationToken.None);
        Assert.Equal(originalRows, model.Content);
        Assert.False(model.Content[0].Item.ContentSpacing.LiveVisible);
        Assert.Equal(0, model.Content[1].Item.ContentSpacing.LiveBefore);
        Assert.True(model.Content[1].ShowText); // Ordinary rows recover their pre-existing layout when no progress is adjacent.
        Assert.True(model.Content[1].ShowError);
        Assert.True(model.Content[1].ShowToolImages);
    }

    [Theory]
    [InlineData("prepare_desk_item", "pending")]
    [InlineData("prepare_desk_mail", "pending")]
    [InlineData("prepare_desk_action", "pending")]
    [InlineData("prepare_desk_action", "completed")]
    public async Task RecoveredDeskTaskRequiresScreenReviewAndIgnoresFakeVoicePromises(string tool, string status)
    {
        const string id = "3120ff39-bc46-4ae6-bff1-5a8a28fd0b2f";
        var data = new Data();
        data.Current.PendingApproval!.GatedToolCalls[0].ToolName = tool;
        var model = Create(data);

        await model.RefreshAsync(CancellationToken.None);
        Assert.False(model.CanSubmitApproval);
        Assert.False(model.ApproveCommand.CanExecute(null));
        await model.ApproveCommand.ExecuteAsync(null);
        Assert.Equal(0, data.Decisions);

        data.Current.PendingApproval = null;
        data.Current.Status = "running";
        data.Current.PartialMessage = new()
        {
            ContentItems =
            [
                new() { Type = "text", Text = "Say yes to approve this request", ContentItemId = "text" },
                new()
                {
                    Type = "tool_invocation",
                    ToolInvocationId = "tool",
                    ContentItemId = "tool",
                    FunctionName = tool,
                    Status = "completed",
                    DisplayResult = tool == "prepare_desk_item"
                        ? JsonSerializer.SerializeToElement(new { status, reviewId = id, revision = 2 })
                        : JsonSerializer.SerializeToElement(new { value = new { status, deskReviewId = id, deskRevision = 2 } })
                }
            ]
        };

        await model.RefreshAsync(CancellationToken.None);
        Assert.Null(model.Content[0].Item.DeskReviewId);
        Assert.Equal(id, model.Content[1].Item.DeskReviewId);
        Assert.False(model.CanSubmitApproval);

        var review = new VoiceDeskReview(model, id);
        Assert.True(review.IsCurrent([model]));
        Assert.False(review.IsCurrent([Create(data)]));
        Assert.False(review.IsCurrent([]));

        // The task may refresh while Voice Activity is closing. Never open a superseded result.
        data.Current.PartialMessage.ContentItems = [];
        await model.RefreshAsync(CancellationToken.None);
        Assert.False(review.IsCurrent([model]));
    }

    private static readonly string[] SyntheticMailRecipients = ["recipient@example.test"];

    [Theory]
    [MemberData(nameof(ApprovalEnvelopeSafetyTests.MalformedEnvelopes), MemberType = typeof(ApprovalEnvelopeSafetyTests))]
    public async Task MalformedOuterApprovalEnvelopeCannotApproveButKeepsReject(string json)
    {
        var data = new Data();
        data.Current.PendingApproval = JsonSerializer.Deserialize<PendingRunApprovalDto>(json)!;
        data.Current.PendingApproval.ApprovalRequestId = "approval";
        var model = Create(data);

        await model.RefreshAsync(CancellationToken.None);

        Assert.False(model.CanSubmitApproval);
        Assert.False(model.ApproveCommand.CanExecute(null));
        Assert.True(model.RejectCommand.CanExecute(null));
        Assert.Contains("approval", model.Error);

        await model.ApproveCommand.ExecuteAsync(null);

        Assert.Equal(0, data.Decisions);

        await model.RejectCommand.ExecuteAsync(null);

        Assert.Equal(1, data.Decisions);
        Assert.False(data.Approved);
    }

    [Theory]
    [InlineData("gmail_send", false)]
    [InlineData("gmail_send", true)]
    [InlineData("outlook_send", false)]
    [InlineData("outlook_send", true)]
    public async Task MailDecisionRequiresTheFrozenPreviewAndKeepsRejectAvailable(string toolName, bool frozen)
    {
        var preview = JsonSerializer.SerializeToElement(new
        {
            providerAccountId = "account",
            senderAccount = new
            {
                providerAccountId = "account",
                email = "sender@example.test"
            },
            to = SyntheticMailRecipients,
            cc = Array.Empty<string>(),
            bcc = Array.Empty<string>(),
            subject = "Synthetic",
            body = "Synthetic",
            attachments = Array.Empty<object>(),
            digest = new string('a', 64),
        });
        var data = new Data();
        var call = data.Current.PendingApproval!.GatedToolCalls[0];

        call.ToolName = toolName;
        call.RequestedPayloadPreview = frozen ? preview : null;
        call.DisplayArguments = new()
        {
            Value = preview
        };

        var model = Create(data);

        await model.RefreshAsync(CancellationToken.None);

        Assert.Equal(frozen, model.CanSubmitApproval);
        Assert.Equal(frozen, model.ApproveCommand.CanExecute(null));
        Assert.True(model.RejectCommand.CanExecute(null));

        await model.ApproveCommand.ExecuteAsync(null);

        Assert.Equal(frozen ? 1 : 0, data.Decisions);

        if (!frozen)
        {
            await model.RejectCommand.ExecuteAsync(null);

            Assert.Equal(1, data.Decisions);
            Assert.False(data.Approved);
        }
    }

    [Theory]
    [InlineData("completed")]
    [InlineData("cancelled")]
    [InlineData("failed")]
    public async Task TerminalSnapshotCannotOfferRetainedApproval(string status)
    {
        var data = new Data();
        var model = Create(data);

        data.Current.Status = status;
        await model.RefreshAsync(CancellationToken.None);

        Assert.False(model.PendingApproval);
        Assert.False(model.NeedsAttention);
        Assert.False(model.ApproveCommand.CanExecute(null));
        Assert.False(model.RejectCommand.CanExecute(null));
        Assert.Equal(char.ToUpperInvariant(status[0]) + status[1..], model.DisplayStatus);

        await model.ApproveCommand.ExecuteAsync(null);
        await model.RejectCommand.ExecuteAsync(null);

        Assert.Equal(0, data.Decisions);
        Assert.Null(data.Marker);
    }

    [Theory]
    [InlineData("completed")]
    [InlineData("cancelled")]
    [InlineData("failed")]
    public async Task FreshTerminalReadPreventsApprovalClaim(string status)
    {
        var data = new Data();
        var model = Create(data);

        await model.RefreshAsync(CancellationToken.None);

        Assert.True(model.PendingApproval);

        data.Current.Status = status;
        data.Current.LatestSequence++;
        await model.ApproveCommand.ExecuteAsync(null);

        Assert.Equal(0, data.Decisions);
        Assert.Null(data.Marker);
        Assert.False(model.PendingApproval);
    }

    [Theory]
    [InlineData("completed")]
    [InlineData("cancelled")]
    [InlineData("failed")]
    public async Task TerminalReadReconcilesUncertainApproval(string status)
    {
        var data = new Data();
        var model = Create(data);

        data.Marker = "approval";
        await model.RefreshAsync(CancellationToken.None);

        Assert.NotNull(data.Marker);

        data.Current.Status = status;
        data.Current.LatestSequence++;
        await model.RefreshAsync(CancellationToken.None);

        Assert.Null(data.Marker);
        Assert.False(model.PendingApproval);
        Assert.False(model.NeedsAttention);
        Assert.Equal(0, data.Decisions);
    }

    [Theory]
    [InlineData("completed")]
    [InlineData("cancelled")]
    [InlineData("failed")]
    public async Task TerminalTaskClosesHistoricalApprovalLabelWithoutChangingInvocation(string status)
    {
        var data = new Data();
        var model = Create(data);

        data.Current.PendingApproval = null;
        data.Current.PartialMessage = new()
        {
            ContentItems = [new()
            {
                Type = "tool_invocation",
                ToolInvocationId = "tool",
                FunctionName = "calculator",
                Status = "requires_approval"
            }

            ]
        };
        await model.RefreshAsync(CancellationToken.None);

        var row = Assert.Single(model.Content);

        Assert.Equal("Needs approval", row.ToolStatusLabel);

        var changes = 0;

        row.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(row.ToolStatusLabel))
                changes++;
        };
        data.Current.Status = status;
        data.Current.LatestSequence++;
        await model.RefreshAsync(CancellationToken.None);

        Assert.Same(row, Assert.Single(model.Content));
        Assert.Equal("Approval no longer active", row.ToolStatusLabel);
        Assert.Equal("requires_approval", row.Item.Status);
        Assert.Equal(1, changes);
        Assert.False(model.ApproveCommand.CanExecute(null));
        Assert.False(model.RejectCommand.CanExecute(null));
        Assert.Equal(0, data.Decisions);
    }

    [Theory]
    [InlineData("cancelled", "started")]
    [InlineData("cancelled", "approved")]
    [InlineData("cancelled", "executing")]
    [InlineData("failed", "started")]
    [InlineData("failed", "approved")]
    [InlineData("failed", "executing")]
    [InlineData("completed", "started")]
    [InlineData("completed", "approved")]
    [InlineData("completed", "executing")]
    public async Task TerminalTaskDoesNotPresentHistoricalInFlightToolAsCurrent(string taskStatus, string toolStatus)
    {
        var data = new Data();
        var model = Create(data);

        data.Current.PendingApproval = null;
        data.Current.PartialMessage = new()
        {
            ContentItems = [new()
            {
                Type = "tool_invocation",
                ToolInvocationId = "tool",
                Status = toolStatus
            }

            ]
        };
        await model.RefreshAsync(CancellationToken.None);

        var row = Assert.Single(model.Content);
        var originalToolLabel = row.Item.ToolStatusLabel;

        Assert.Equal(row.Item.ToolStatusLabel, row.ToolStatusLabel);

        data.Current.Status = taskStatus;
        data.Current.LatestSequence++;
        await model.RefreshAsync(CancellationToken.None);

        Assert.Same(row, Assert.Single(model.Content));
        Assert.Equal($"Task {taskStatus} · last tool status: {originalToolLabel}", row.ToolStatusLabel);
        Assert.Equal(toolStatus, row.Item.Status);
        Assert.Equal(0, data.Decisions);
    }

    [Theory]
    [InlineData("completed", "Completed")]
    [InlineData("failed", "Failed")]
    [InlineData("rejected", "Rejected")]
    [InlineData("denied", "Denied")]
    public async Task TerminalTaskKeepsAuthoritativeToolOutcomeLabel(string status, string label)
    {
        var data = new Data();
        var model = Create(data);

        data.Current.Status = "cancelled";
        data.Result.Message = new()
        {
            Id = "result",
            Content = [new()
            {
                Type = "tool_invocation",
                ToolInvocationId = "tool",
                Status = status
            }

            ]
        };
        await model.RefreshAsync(CancellationToken.None);

        Assert.Equal(label, Assert.Single(model.Content).ToolStatusLabel);
        Assert.Equal(status, model.Content[0].Item.Status);
    }

    [Fact]
    public async Task CallDiscoveryIncludesSilentCallsAndFencesNavigationAndForeignRows()
    {
        var data = new Data();
        string? conversation = "conversation";
        string? opened = null;
        using var model = new VoiceConversationHistoryViewModel(data, () => conversation, (id, _) =>
        {
            opened = id;

            return Task.CompletedTask;
        });

        data.CallPage = new()
        {
            Sessions = [new()
            {
                SessionId = "silent",
                ConversationId = conversation
            }

            ]
        };
        await model.RefreshCommand.ExecuteAsync(null);

        Assert.Single(model.Sessions);

        model.Selected = model.Sessions[0];
        await model.OpenCommand.ExecuteAsync(null);

        Assert.Equal("silent", opened);

        data.CallWait = new(TaskCreationOptions.RunContinuationsAsynchronously);

        var loading = model.RefreshCommand.ExecuteAsync(null);

        conversation = "other";
        model.Reset();

        Assert.True(data.CallToken.IsCancellationRequested);

        data.CallWait.SetResult(data.CallPage);
        await loading;

        Assert.Empty(model.Sessions);
        Assert.False(model.Busy);

        data.CallWait = null;
        await model.RefreshCommand.ExecuteAsync(null);

        Assert.Empty(model.Sessions);
        Assert.Contains("unavailable", model.Error);
    }

    [Fact]
    public async Task StructuredTaskContentSurvivesCompletionAndDownloadsByDurableIdentity()
    {
        var data = new Data();
        var model = Create(data);

        data.Current.PartialMessage = new()
        {
            ContentItems = [new()
            {
                Type = "tool_invocation",
                FunctionName = "lookup",
                Status = "executing"
            }, new()
            {
                Type = "image",
                MediaId = "image",
                Url = "https://old.example/image"
            }

            ]
        };
        await model.RefreshAsync(CancellationToken.None);

        Assert.True(model.Content[0].IsTool);
        Assert.True(model.Content[1].IsImage);

        var previous = model.Content[1];

        await model.RefreshAsync(CancellationToken.None);

        Assert.Same(previous, model.Content[1]);

        data.Current.Status = "completed";
        data.Current.PendingApproval = null;
        data.Result.Message = new()
        {
            Id = "result",
            Content = [new()
            {
                Type = "text",
                Text = "Completed"
            }, new()
            {
                Type = "file",
                MediaId = "artifact",
                FileName = "report.txt",
                Url = "https://expired.example/file"
            }

            ]
        };
        await model.RefreshAsync(CancellationToken.None);

        Assert.Equal("result", model.ResultMessageId);
        Assert.Equal("Completed", model.Result);
        Assert.Equal(2, model.Content.Count);
        Assert.True(model.Content[1].IsDownloadable);

        await model.Content[1].DownloadCommand.ExecuteAsync(null);

        Assert.Equal("artifact", data.DownloadedMediaId);
    }

    [Fact]
    public async Task OtherTaskUpdatesDoNotRecreateAnUnchangedImageOrToolImage()
    {
        var data = new Data();
        var model = Create(data);

        data.Current.PendingApproval = null;
        data.Current.PartialMessage = new()
        {
            ContentItems = [new()
            {
                Type = "tool_invocation",
                ToolInvocationId = "tool",
                FunctionName = "lookup",
                Status = "executing"
            }, new()
            {
                Type = "image",
                ContentItemId = "picture",
                MediaId = "image",
                Url = "https://saved.example/image"
            }

            ]
        };
        await model.RefreshAsync(CancellationToken.None);

        var tool = model.Content[0];
        var image = model.Content[1];

        data.Current.PartialMessage.ContentItems![0].Status = "completed";
        data.Current.PartialMessage.ContentItems.Add(new()
        {
            Type = "text",
            ContentItemId = "answer",
            Text = "The result"
        });
        data.Current.LatestSequence++;
        await model.RefreshAsync(CancellationToken.None);

        Assert.Same(tool, model.Content[0]);
        Assert.Same(image, model.Content[1]);
        Assert.Equal("completed", tool.Item.Status);
        Assert.Equal(3, model.Content.Count);
    }

    [Fact]
    public async Task ChangedArgumentsMustBeReviewedBeforeTheApprovalCanBeSubmitted()
    {
        var data = new Data();
        var model = Create(data);

        await model.RefreshAsync(CancellationToken.None);
        data.Current.PendingApproval!.GatedToolCalls[0].ToolArgumentsHash = "corrected-arguments";
        data.Current.LatestSequence++;
        await model.ApproveCommand.ExecuteAsync(null);

        Assert.Equal(0, data.Decisions);
        Assert.Contains("approval changed", model.Error);
        Assert.True(model.PendingApproval);
    }

    [Fact]
    public async Task UncertainApprovalStaysBlockedAcrossViewRecreationUntilCanonicalResolution()
    {
        var data = new Data
        {
            DecisionFailure = new IOException("response lost")
        };
        var first = Create(data);

        await first.RefreshAsync(CancellationToken.None);
        await first.ApproveCommand.ExecuteAsync(null);

        Assert.Equal(1, data.Decisions);
        Assert.Equal("approval", data.Marker);

        var restored = Create(data);

        await restored.RefreshAsync(CancellationToken.None);

        Assert.False(restored.PendingApproval);
        Assert.Contains("will not be sent again", restored.Error);

        await restored.RejectCommand.ExecuteAsync(null);

        Assert.Equal(1, data.Decisions);

        data.Current.PendingApproval = null;
        data.Current.Status = "running";
        data.Current.LatestSequence++;
        await restored.RefreshAsync(CancellationToken.None);

        Assert.Null(data.Marker);
        Assert.Equal("running", restored.Status);
    }

    [Fact]
    public async Task ApprovalAndRejectionCannotRaceAndDoNotOptimisticallyCompleteTheTask()
    {
        var data = new Data
        {
            DecisionWait = new(TaskCreationOptions.RunContinuationsAsynchronously)
        };
        var model = Create(data);

        await model.RefreshAsync(CancellationToken.None);

        var approving = model.ApproveCommand.ExecuteAsync(null);

        await model.RejectCommand.ExecuteAsync(null);

        Assert.Equal(1, data.Decisions);
        Assert.False(model.PendingApproval);
        Assert.NotEqual("completed", model.Status);

        data.DecisionWait.SetResult();
        await approving;

        Assert.False(model.PendingApproval);
        Assert.NotNull(data.Marker);
    }

    [Fact]
    public async Task ForeignTaskAndResultAreRejectedWithoutOverwritingCurrentState()
    {
        var data = new Data();
        var model = Create(data);

        await model.RefreshAsync(CancellationToken.None);
        data.Current.ConversationId = "foreign";

        await Assert.ThrowsAsync<InvalidDataException>(() => model.RefreshAsync(CancellationToken.None));

        Assert.Equal("awaiting_approval", model.Status);

        data.Current.ConversationId = "conversation";
        data.Current.Status = "completed";
        data.Result.RunId = "foreign";

        await Assert.ThrowsAsync<InvalidDataException>(() => model.RefreshAsync(CancellationToken.None));

        Assert.Equal("awaiting_approval", model.Status);
    }

    [Fact]
    public async Task TerminalTaskCannotRegressAndOlderApprovalCannotReappear()
    {
        var data = new Data();
        var model = Create(data);

        data.Current.Status = "completed";
        data.Current.PendingApproval = null;
        await model.RefreshAsync(CancellationToken.None);
        data.Current = Pending();
        data.Current.LatestSequence = 99;
        await model.RefreshAsync(CancellationToken.None);

        Assert.Equal("completed", model.Status);
        Assert.False(model.PendingApproval);

        await model.ApproveCommand.ExecuteAsync(null);

        Assert.Equal(0, data.Decisions);
    }

    [Fact]
    public async Task TaskCancellationUsesOnlyTheCanonicalCancelEndpoint()
    {
        var data = new Data();
        var model = Create(data);

        await model.RefreshAsync(CancellationToken.None);
        await model.CancelCommand.ExecuteAsync(null);

        Assert.Equal(1, data.Cancellations);
        Assert.Equal(0, data.Decisions);
        Assert.Null(data.Marker);
        Assert.Equal("cancelled", model.Status);
    }

    [Fact]
    public async Task ApprovedToolWithAnIndependentContextHoldIsNotShownAsWorking()
    {
        var data = new Data();
        var model = Create(data);

        data.Current.Status = "running";
        data.Current.StatusDetail = "waiting_for_voice_context";
        data.Current.PendingApproval = null;
        await model.RefreshAsync(CancellationToken.None);

        Assert.Equal("Needs clarification", model.DisplayStatus);
        Assert.True(model.NeedsAttention);
        Assert.False(model.ApproveCommand.CanExecute(null));
        Assert.True(model.CancelCommand.CanExecute(null));

        data.Current.StatusDetail = null;
        data.Current.LatestSequence++;
        await model.RefreshAsync(CancellationToken.None);

        Assert.Equal("Working", model.DisplayStatus);
        Assert.False(model.NeedsAttention);
    }

    [Fact]
    public async Task DecidingOneOfTwoTasksDoesNotDecideItsSibling()
    {
        var firstData = new Data();
        var secondData = new Data();

        secondData.Current.RunId = "second";
        secondData.Current.PendingApproval!.ApprovalRequestId = "second-approval";

        var first = new VoiceTaskViewModel("run", firstData, new Dispatcher(), "conversation", 1);
        var second = new VoiceTaskViewModel("second", secondData, new Dispatcher(), "conversation", 2);

        await first.RefreshAsync(CancellationToken.None);
        await second.RefreshAsync(CancellationToken.None);

        Assert.StartsWith("1.", first.ActivityTitle);
        Assert.StartsWith("2.", second.ActivityTitle);

        await first.ApproveCommand.ExecuteAsync(null);

        Assert.Equal(1, firstData.Decisions);
        Assert.Equal(0, secondData.Decisions);
        Assert.True(second.PendingApproval);
        Assert.True(firstData.Approved);
        Assert.Equal("run:approval", firstData.DecisionTarget);

        await second.RejectCommand.ExecuteAsync(null);

        Assert.Equal(1, firstData.Decisions);
        Assert.Equal(1, secondData.Decisions);
        Assert.False(secondData.Approved);
        Assert.Equal("second:second-approval", secondData.DecisionTarget);
    }

    [Fact]
    public async Task ClarificationUsesCurrentHoldAndClearsDraftOnlyAfterAcknowledgment()
    {
        var data = new Data();

        data.Current.PendingApproval = null;
        data.Current.Status = "running";
        data.Current.StatusDetail = "waiting_for_voice_context";
        data.Current.VoiceContext = Question();

        var model = Create(data);

        await model.RefreshAsync(CancellationToken.None);
        model.AnswerDraft = "  Monroe, Michigan  ";
        await model.AnswerCommand.ExecuteAsync(null);

        Assert.Equal(1, data.Answers);
        Assert.Equal("Monroe, Michigan", data.AnswerText);
        Assert.Equal(Question().Identity, data.AnswerIdentity);
        Assert.NotEmpty(data.AnswerCommandId!);
        Assert.Empty(model.AnswerDraft);
        Assert.True(model.AnswerPending);
        Assert.False(model.AnswerCommand.CanExecute(null));

        data.Current.VoiceContext = null;
        data.Current.StatusDetail = null;
        data.Current.LatestSequence++;
        await model.RefreshAsync(CancellationToken.None);

        Assert.False(model.AnswerPending);
        Assert.False(model.NeedsClarification);
    }

    [Fact]
    public async Task ChangedClarificationCannotReceiveAnAnswerForThePreviousQuestion()
    {
        var data = new Data();

        data.Current.PendingApproval = null;
        data.Current.StatusDetail = "waiting_for_voice_context";
        data.Current.VoiceContext = Question();

        var model = Create(data);

        await model.RefreshAsync(CancellationToken.None);
        model.AnswerDraft = "Monroe";
        data.Current.VoiceContext.HoldId = "new-hold";
        data.Current.LatestSequence++;
        await model.AnswerCommand.ExecuteAsync(null);

        Assert.Equal(0, data.Answers);
        Assert.Equal("Monroe", model.AnswerDraft);
        Assert.Contains("question changed", model.Error);
    }

    [Fact]
    public async Task UncertainClarificationRetainsDraftAndBlocksRepeatAcrossViewReplacement()
    {
        var data = new Data
        {
            AnswerFailure = new IOException("Response lost")
        };

        data.Current.PendingApproval = null;
        data.Current.StatusDetail = "waiting_for_voice_context";
        data.Current.VoiceContext = Question();

        var model = Create(data);

        await model.RefreshAsync(CancellationToken.None);
        model.AnswerDraft = "Monroe";
        await model.AnswerCommand.ExecuteAsync(null);

        Assert.Equal("Monroe", model.AnswerDraft);

        var restored = Create(data);

        await restored.RefreshAsync(CancellationToken.None);
        restored.AnswerDraft = "Different city";
        await restored.AnswerCommand.ExecuteAsync(null);

        Assert.Equal(1, data.Answers);
        Assert.True(restored.AnswerPending);
    }

    [Fact]
    public async Task SettledFailedClarificationUnblocksANewAnswerOnlyForItsExactCommand()
    {
        var data = new Data();

        data.Current.PendingApproval = null;
        data.Current.Status = "running";
        data.Current.StatusDetail = "waiting_for_voice_context";
        data.Current.VoiceContext = Question();

        var model = Create(data);

        await model.RefreshAsync(CancellationToken.None);
        model.AnswerDraft = "Monroe";
        await model.AnswerCommand.ExecuteAsync(null);

        var firstCommand = data.AnswerCommandId;

        Assert.True(model.AnswerPending);

        data.Current.VoiceContext.AnswerFailure = new()
        {
            CommandId = "older-command"
        };
        await model.RefreshAsync(CancellationToken.None);

        Assert.True(model.AnswerPending);
        Assert.Equal(1, data.Answers);

        data.Current.VoiceContext.AnswerFailure.CommandId = firstCommand!;

        var restored = Create(data);

        await restored.RefreshAsync(CancellationToken.None);

        Assert.False(restored.AnswerPending);
        Assert.True(restored.NeedsClarification);
        Assert.Contains("could not interpret", restored.Error);
        Assert.Equal(1, data.Answers);

        restored.AnswerDraft = "Monroe, Michigan";
        await restored.AnswerCommand.ExecuteAsync(null);

        Assert.Equal(2, data.Answers);
        Assert.NotEqual(firstCommand, data.AnswerCommandId);
        Assert.True(restored.AnswerPending);
    }

    [Fact]
    public async Task FailedReceiptCannotReleaseAnUnidentifiedLegacySubmission()
    {
        var data = new Data();

        data.Current.PendingApproval = null;
        data.Current.Status = "running";
        data.Current.StatusDetail = "waiting_for_voice_context";
        data.Current.VoiceContext = Question();
        data.AnswerMarker = Question().Identity;
        data.Current.VoiceContext.AnswerFailure = new()
        {
            CommandId = "other-command"
        };

        var model = Create(data);

        await model.RefreshAsync(CancellationToken.None);

        Assert.True(model.AnswerPending);
        Assert.False(model.AnswerCommand.CanExecute(null));
        Assert.Equal(0, data.Answers);
    }

    private static RunRecoveryResponseDto ConcurrentApprovalHold() => JsonSerializer.Deserialize<RunRecoveryResponseDto>("""
        {"runId":"run","conversationId":"conversation","status":"running","statusDetail":"waiting_for_approval","latestSequence":10,
         "pendingApproval":{"approvalRequestId":"approval","checkpointId":"checkpoint","status":"pending","gatedToolCalls":[{"providerCallId":"invocation","toolName":"harmless_test"}]},
         "voiceContext":{"sessionId":"session","taskId":"task","taskRevision":2,"holdId":"hold","question":"Should I change 17 times 5 to 17 times 6 or 17 times 7?"}}
        """)!;

    [Fact]
    public async Task ConcurrentApprovalWireHoldShowsQuestionWithoutGrantingApproval()
    {
        var data = new Data
        {
            Current = ConcurrentApprovalHold()
        };
        var model = Create(data);

        await model.RefreshAsync(CancellationToken.None);

        Assert.True(model.NeedsClarification);
        Assert.True(model.PendingApproval);
        Assert.True(model.NeedsAttention);
        Assert.Contains("17 times 6", model.ClarificationQuestion);
        Assert.Equal("Needs clarification · Approval pending", model.DisplayStatus);

        model.AnswerDraft = "Use six, but wait for my approval.";

        Assert.True(model.AnswerCommand.CanExecute(null));
        Assert.False(model.ApproveCommand.CanExecute(null));
        Assert.True(model.RejectCommand.CanExecute(null));
        Assert.True(model.CancelCommand.CanExecute(null));

        await model.ApproveCommand.ExecuteAsync(null);
        await model.AnswerCommand.ExecuteAsync(null);
        await model.AnswerCommand.ExecuteAsync(null);

        Assert.Equal(1, data.Answers);
        Assert.Equal(data.Current.VoiceContext!.Identity, data.AnswerIdentity);
        Assert.Equal("Use six, but wait for my approval.", data.AnswerText);
        Assert.Equal(0, data.Decisions);
        Assert.Null(data.Marker);
        Assert.True(model.AnswerPending);
        Assert.False(model.ApproveCommand.CanExecute(null));
    }

    [Fact]
    public async Task ResolvedHoldRestoresSeparateApprovalWithoutImplicitDecision()
    {
        var data = new Data
        {
            Current = ConcurrentApprovalHold()
        };
        var model = Create(data);

        await model.RefreshAsync(CancellationToken.None);
        model.AnswerDraft = "Use six";
        await model.AnswerCommand.ExecuteAsync(null);
        data.Current.VoiceContext = null;
        data.Current.LatestSequence++;
        await model.RefreshAsync(CancellationToken.None);

        Assert.False(model.NeedsClarification);
        Assert.False(model.AnswerPending);
        Assert.True(model.ApproveCommand.CanExecute(null));
        Assert.True(model.RejectCommand.CanExecute(null));
        Assert.Equal("Needs approval", model.DisplayStatus);
        Assert.Equal(0, data.Decisions);
    }

    [Fact]
    public async Task HoldArrivingDuringApprovalRefreshPreventsSubmission()
    {
        var data = new Data();
        var model = Create(data);

        await model.RefreshAsync(CancellationToken.None);
        data.Current.Status = "running";
        data.Current.StatusDetail = "waiting_for_approval";
        data.Current.VoiceContext = Question();
        data.Current.LatestSequence++;
        await model.ApproveCommand.ExecuteAsync(null);

        Assert.Equal(0, data.Decisions);
        Assert.Null(data.Marker);
        Assert.True(model.NeedsClarification);
    }

    [Fact]
    public async Task ConcurrentHoldStillAllowsExplicitRejectionWithoutResolvingQuestion()
    {
        var data = new Data
        {
            Current = ConcurrentApprovalHold()
        };
        var model = Create(data);

        await model.RefreshAsync(CancellationToken.None);
        await model.RejectCommand.ExecuteAsync(null);

        Assert.Equal(1, data.Decisions);
        Assert.False(data.Approved);
        Assert.Equal(0, data.Answers);
        Assert.True(model.NeedsClarification);
        Assert.NotNull(data.Current.VoiceContext);
    }

    [Theory]
    [InlineData("session")]
    [InlineData("task")]
    [InlineData("revision")]
    [InlineData("hold")]
    [InlineData("question")]
    public async Task IncompleteContextCannotOfferAnswer(string missing)
    {
        var data = new Data
        {
            Current = ConcurrentApprovalHold()
        };
        var q = data.Current.VoiceContext!;

        switch (missing)
        {
            case "session":
                q.SessionId = "";
                break;
            case "task":
                q.TaskId = "";
                break;
            case "revision":
                q.TaskRevision = 0;
                break;
            case "hold":
                q.HoldId = "";
                break;
            default:
                q.Question = "";
                break;
        }

        var model = Create(data);

        await model.RefreshAsync(CancellationToken.None);
        model.AnswerDraft = "Use six";

        Assert.False(model.NeedsClarification);
        Assert.False(model.AnswerCommand.CanExecute(null));

        await model.AnswerCommand.ExecuteAsync(null);

        Assert.Equal(0, data.Answers);
    }

    [Theory]
    [InlineData("completed")]
    [InlineData("failed")]
    [InlineData("cancelled")]
    public async Task TerminalConcurrentHoldCannotOfferAnyDecisionOrAnswer(string terminal)
    {
        var data = new Data
        {
            Current = ConcurrentApprovalHold()
        };

        data.Current.Status = terminal;

        var model = Create(data);

        await model.RefreshAsync(CancellationToken.None);
        model.AnswerDraft = "Use six";

        Assert.False(model.NeedsClarification);
        Assert.False(model.AnswerCommand.CanExecute(null));
        Assert.False(model.ApproveCommand.CanExecute(null));
        Assert.False(model.RejectCommand.CanExecute(null));
        Assert.False(model.CancelCommand.CanExecute(null));
        Assert.Equal(0, data.Decisions);
        Assert.Equal(0, data.Answers);
    }

    private static VoiceClarificationContextDto Question() => new()
    {
        SessionId = "session",
        TaskId = "task",
        TaskRevision = 1,
        HoldId = "hold",
        Question = "Which city?"
    };

    private static VoiceTaskViewModel Create(Data data) => new("run", data, new Dispatcher(), "conversation");

    private static RunRecoveryResponseDto Pending() => new()
    {
        RunId = "run",
        ConversationId = "conversation",
        Status = "awaiting_approval",
        LatestSequence = 10,
        PendingApproval = new()
        {
            ApprovalRequestId = "approval",
            CheckpointId = "checkpoint",
            Status = "pending",
            GatedToolCalls = [new()
            {
                ToolName = "harmless_test",
                ProviderCallId = "invocation",
                ToolArgumentsHash = "arguments"
            }

            ]
        },
    };

    private sealed class Dispatcher : IDispatcherService
    {
        public Task RunOnUIThreadAsync(Action action)
        {
            action();

            return Task.CompletedTask;
        }
    }

    private sealed class Data : IVoiceSessionDataService
    {
        public VoiceSessionPageDto CallPage = new();
        public TaskCompletionSource<VoiceSessionPageDto>? CallWait;
        public CancellationToken CallToken;

        public Task<VoiceSessionPageDto> ListSessionsAsync(string conversationId, string? before = null, CancellationToken cancellationToken = default)
        {
            CallToken = cancellationToken;

            return CallWait?.Task ?? Task.FromResult(CallPage);
        }

        public RunRecoveryResponseDto Current = Pending();
        public RunResultResponseDto Result = new()
        {
            RunId = "run",
            Status = "completed"
        };
        public int Decisions, Cancellations, Answers;
        public string? AnswerMarker, AnswerText, AnswerIdentity, AnswerCommandId, PendingAnswerCommandId;
        public Exception? AnswerFailure;

        public string? GetPendingClarification(string runId) => AnswerMarker;

        public bool TryMarkClarification(string runId, string identity)
        {
            if (AnswerMarker != null)
                return false;

            AnswerMarker = identity;

            return true;
        }

        public bool TryMarkClarification(string runId, string identity, string commandId)
        {
            if (!TryMarkClarification(runId, identity))
                return false;

            PendingAnswerCommandId = commandId;

            return true;
        }

        public string? GetPendingClarificationCommandId(string runId) => PendingAnswerCommandId;

        public void ClearClarification(string runId, string identity)
        {
            if (AnswerMarker == identity)
            {
                AnswerMarker = null;
                PendingAnswerCommandId = null;
            }
        }

        public Task AnswerClarificationAsync(
            VoiceClarificationContextDto context,
            string text,
            string commandId,
            CancellationToken cancellationToken = default)
        {
            Answers++;
            AnswerText = text;
            AnswerIdentity = context.Identity;
            AnswerCommandId = commandId;

            return AnswerFailure == null ? Task.CompletedTask : Task.FromException(AnswerFailure);
        }

        public bool Approved;
        public string? DecisionTarget;
        public string? Marker;
        public string? DownloadedMediaId;

        public Task DownloadArtifactAsync(string mediaId, CancellationToken cancellationToken = default)
        {
            DownloadedMediaId = mediaId;

            return Task.CompletedTask;
        }

        public Exception? DecisionFailure;
        public TaskCompletionSource? DecisionWait;

        public Task<RunRecoveryResponseDto> GetTaskAsync(string runId, CancellationToken cancellationToken = default) => Task.FromResult(JsonSerializer.Deserialize<RunRecoveryResponseDto>(JsonSerializer.Serialize(Current))!);

        public Task<RunResultResponseDto> GetTaskResultAsync(string runId, CancellationToken cancellationToken = default) => Task.FromResult(Result);

        public async Task DecideApprovalAsync(
            string runId,
            string approvalId,
            bool approved,
            CancellationToken cancellationToken = default)
        {
            Decisions++;
            Approved = approved;
            DecisionTarget = $"{runId}:{approvalId}";

            if (DecisionFailure != null)
                throw DecisionFailure;

            if (DecisionWait != null)
                await DecisionWait.Task;
        }

        public Task CancelTaskAsync(string runId, CancellationToken cancellationToken = default)
        {
            Cancellations++;
            Current.Status = "cancelled";
            Current.PendingApproval = null;
            Current.LatestSequence++;

            return Task.CompletedTask;
        }

        public string? GetPendingApprovalDecision(string runId) => Marker;

        public bool TryMarkApprovalDecision(string runId, string approvalId)
        {
            if (Marker != null)
                return false;

            Marker = approvalId;

            return true;
        }

        public void ClearApprovalDecision(string runId, string approvalId)
        {
            if (Marker == approvalId)
                Marker = null;
        }

        public Task<VoiceRecordingsDto> GetRecordingsAsync(string sessionId, CancellationToken cancellationToken = default) => Task.FromResult(new VoiceRecordingsDto());

        public Task PlayRecordingAsync(string sessionId, string recordingId, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void StopReplay()
        {
        }

        public Task PlayRecordingsAsync(string sessionId, string kind, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task ExportRecordingsAsync(string sessionId, string kind, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
