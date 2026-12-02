using System.Collections.ObjectModel;
using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Chat;
using GaiaDesktop.Shared.ViewModels;

namespace GaiaDesktop.Tests;

public sealed class MessageContentSpacingTests
{
    private static MessageContentItem Progress(string id = "one") => new() { Type = "intermediate_text", ContentItemId = $"subagent_update_{id}", Text = "Parent update" };
    private static MessageContentItem Text(string text = "Answer") => new() { Type = "text", Text = text };
    private static MessageContentItem Tool() => new() { Type = "tool_invocation", ToolInvocationId = "tool" };

    [Fact]
    public void ChatAdjacencyBalancesProgressWithAnswersAndToolsWithoutReorderingOrEdgeMargins()
    {
        var content = new[] { Text(), Progress("first"), Tool(), Progress("second"), Text() };
        var original = content.ToArray();
        MessageContentSpacing.ApplyChat(content);
        Assert.Equal([0d, 12, 12, 6, 12], content.Select(item => item.ContentSpacing.ChatBefore));
        Assert.Equal(12, 6 + content[3].ContentSpacing.ChatBefore); // The preceding tool already contributes six.
        Assert.All(new[] { content[1], content[3] }, item => Assert.Equal(0, item.ContentSpacing.ChatIntermediateAfter));
        Assert.Equal(original, content);
        var edge = Progress();
        MessageContentSpacing.ApplyChat([edge]);
        Assert.Equal(0, edge.ContentSpacing.ChatBefore);
        Assert.Equal(0, edge.ContentSpacing.ChatIntermediateAfter);
    }

    [Fact]
    public void OrdinaryContentKeepsItsSpacingAndHiddenItemsDoNotBreakVisibleAdjacency()
    {
        var diagnostic = new MessageContentItem { Type = "intermediate_text", ContentItemId = "diagnostic", Text = "Diagnostic" };
        var ordinary = new[] { Text(), Tool(), diagnostic, Text() };
        MessageContentSpacing.ApplyChat(ordinary);
        Assert.All(ordinary, item => Assert.Equal(0, item.ContentSpacing.ChatBefore));
        Assert.Equal(12, diagnostic.ContentSpacing.ChatIntermediateAfter);
        var emptyOrdinary = Text("");
        MessageContentSpacing.ApplyChat([emptyOrdinary]);
        MessageContentSpacing.ApplyLive([emptyOrdinary]);
        Assert.True(emptyOrdinary.ContentSpacing.ChatVisible);
        Assert.True(emptyOrdinary.ContentSpacing.LiveVisible);
        Assert.Equal(12, emptyOrdinary.ContentSpacing.LiveAfter);

        var content = new[] { Progress(), Text(" "), new MessageContentItem { Type = "image", MediaId = "saved" }, Tool() };
        MessageContentSpacing.ApplyChat(content);
        Assert.False(content[1].ContentSpacing.ChatVisible);
        Assert.False(content[2].ContentSpacing.ChatVisible); // Media has its separate existing grid.
        Assert.Equal(12, content[3].ContentSpacing.ChatBefore);
    }

    [Fact]
    public void StreamedIdentityTypeTextAndCollectionChangesRecomputeTheSameCanonicalItems()
    {
        var pending = new MessageContentItem { Type = "intermediate_text", ContentItemId = "diagnostic", Text = "" };
        var tool = Tool();
        var message = new ChatMessageViewModel { Content = new ObservableCollection<MessageContentItem> { tool, pending } };
        Assert.True(pending.ContentSpacing.ChatVisible); // Ordinary rows keep their existing layout until explicit progress exists.
        pending.Text = "Update";
        Assert.False(message.HasInlineParentProgress);
        pending.ContentItemId = "subagent_update_streamed";
        Assert.True(message.HasInlineParentProgress);
        Assert.Equal(6, pending.ContentSpacing.ChatBefore);
        message.Content.Move(1, 0);
        Assert.Same(pending, message.Content[0]);
        Assert.Equal(0, pending.ContentSpacing.ChatBefore);
        Assert.Equal(12, tool.ContentSpacing.ChatBefore);
        pending.Type = "reasoning_text";
        Assert.False(message.HasInlineParentProgress);
        Assert.Equal(0, tool.ContentSpacing.ChatBefore);
        pending.Type = "intermediate_text";
        pending.Text = " ";
        Assert.False(message.HasInlineParentProgress);
        Assert.False(pending.ContentSpacing.ChatVisible);
        Assert.Equal(0, tool.ContentSpacing.ChatBefore);
    }

    [Fact]
    public void LiveProgressKeepsOrdinaryRowsAndChatProjectionIndependentWithoutTrailingProgressSpace()
    {
        var content = new[] { Text(), Progress("first"), Tool(), Progress("last") };
        MessageContentSpacing.ApplyChat(content);
        var chat = content.Select(item => (item.ContentSpacing.ChatBefore, item.ContentSpacing.ChatIntermediateAfter)).ToArray();
        MessageContentSpacing.ApplyLive(content);
        Assert.Equal([0d, 0, 12, 0], content.Select(item => item.ContentSpacing.LiveBefore));
        Assert.Equal([12d, 0, 12, 0], content.Select(item => item.ContentSpacing.LiveAfter));
        Assert.Equal(chat, content.Select(item => (item.ContentSpacing.ChatBefore, item.ContentSpacing.ChatIntermediateAfter)));
        var hidden = Text("");
        MessageContentSpacing.ApplyLive([content[1], hidden, content[2]]);
        Assert.False(hidden.ContentSpacing.LiveVisible);
        Assert.Equal(12, content[2].ContentSpacing.LiveBefore);
    }

    [Fact]
    public void DerivedSpacingNeverChangesEitherWireSerialization()
    {
        var content = new[] { Progress(), Tool(), Text() };
        var systemJson = JsonSerializer.Serialize(content);
        var legacyJson = Newtonsoft.Json.JsonConvert.SerializeObject(content);
        MessageContentSpacing.ApplyChat(content);
        MessageContentSpacing.ApplyLive(content);
        Assert.Equal(systemJson, JsonSerializer.Serialize(content));
        Assert.Equal(legacyJson, Newtonsoft.Json.JsonConvert.SerializeObject(content));
        Assert.DoesNotContain("ContentSpacing", systemJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ContentSpacing", legacyJson, StringComparison.OrdinalIgnoreCase);
    }
}
