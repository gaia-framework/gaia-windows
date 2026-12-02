using Gaia.Sdk.Contracts.Models.Tasks;
using GaiaDesktop.Shared.Models.Tasks;
using System.Text.Json.Nodes;

namespace GaiaDesktop.Tests.Tasks;

public sealed class ScheduledTaskDraftTests
{
    internal static ScheduledTask Fixture() => new()
    {
        Id = "task-1", UserId = "owner", Status = "paused", ExecutionMode = "run",
        ConversationRoutingPolicy = "dedicated_conversation", DeliveryChannels = ["conversation", "email"],
        Schedule = new TaskSchedule { Timezone = "America/New_York", DueAt = DateTimeOffset.Parse("2030-01-02T14:00:00Z", System.Globalization.CultureInfo.InvariantCulture) },
        Payload = JsonNode.Parse("""{"kind":"run","content":[{"type":"text","text":"Review notes"},{"type":"text","text":"Use bullets"}],"model":"saved-model","instructions":"Keep it short","settings":{"reasoningEffort":"low"},"execution":{"maxToolCallRounds":3}}""")!.AsObject(),
    };

    [Fact]
    public void CreationKeepsServerDefaultsAndSeparatesDestinations()
    {
        var draft = new ScheduledTaskDraft { Text = "Remember the notes", Timezone = "UTC", ConversationId = "unused" };

        var request = draft.CreateRequest();

        Assert.Equal("message", request["executionMode"]!.GetValue<string>());
        Assert.False(request.ContainsKey("conversationId"));
        Assert.Null(request["payload"]!["model"]);
        draft.ExistingConversation = true;
        Assert.Equal("unused", draft.CreateRequest()["conversationId"]!.GetValue<string>());
        draft.ConversationId = string.Empty;
        Assert.Throws<InvalidOperationException>(() => draft.CreateRequest());
    }

    [Theory]
    [InlineData("daily", "0 30 9 * * *")]
    [InlineData("weekdays", "0 30 9 * * 1-5")]
    [InlineData("weekly", "0 30 9 * * 3")]
    public void RepeatPresetsUseSixFieldSchedules(string repeat, string cron)
    {
        var draft = new ScheduledTaskDraft
        {
            Text = "Remember", Timezone = "UTC", Repeat = repeat, Weekday = 3,
            LocalDateTime = new DateTime(2030, 1, 2, 9, 30, 0, DateTimeKind.Unspecified),
        };

        Assert.Equal(cron, draft.CreateRequest()["schedule"]!["recurrenceRule"]!.GetValue<string>());
    }

    [Fact]
    public void EditPreservesAdvancedFieldsAndLatestModel()
    {
        var original = Fixture();
        var latest = original with { Payload = (JsonObject)original.Payload.DeepClone() };
        latest.Payload["model"] = "new-model";
        var draft = ScheduledTaskDraft.FromTask(original);
        draft.Text = "Changed notes";

        var update = draft.UpdateRequest(original, latest);

        Assert.Equal("new-model", update["payload"]!["model"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(latest.Payload["settings"], update["payload"]!["settings"]));
        Assert.True(JsonNode.DeepEquals(latest.Payload["execution"], update["payload"]!["execution"]));
        Assert.False(update.ContainsKey("schedule"));
        Assert.False(update.ContainsKey("deliveryChannels"));
        Assert.Equal("Review notes\n\nUse bullets", original.Text);
        Assert.Equal("Changed notes", Assert.Single(update["payload"]!["content"]!.AsArray())!["text"]!.GetValue<string>());
    }

    [Fact]
    public void UnchangedEditsAndModelOnlyChangesPreserveMultipartContent()
    {
        var task = Fixture();
        var draft = ScheduledTaskDraft.FromTask(task);

        Assert.Empty(draft.UpdateRequest(task, task));
        draft.Model = string.Empty;
        var update = draft.UpdateRequest(task, task);

        Assert.Null(update["payload"]!["model"]);
        Assert.True(JsonNode.DeepEquals(task.Payload["content"], update["payload"]!["content"]));
    }

    [Fact]
    public void TextEditPreservesMediaOrderAndLatestPartMetadata()
    {
        var original = Fixture();
        original.Payload["content"] = JsonNode.Parse("""
            [{"type":"image","mediaId":"image-1"},
             {"type":"text","text":"Review notes","metadata":{"source":"original"}},
             {"type":"file","mediaId":"file-1"}]
            """);
        var latest = original with { Payload = (JsonObject)original.Payload.DeepClone() };
        latest.Payload["content"]![1]!["metadata"]!["source"] = "updated";
        var draft = ScheduledTaskDraft.FromTask(original);
        draft.Text = "Changed notes";

        var update = draft.UpdateRequest(original, latest);

        var expected = (JsonArray)latest.Payload["content"]!.DeepClone();
        expected[1]!["text"] = "Changed notes";
        Assert.True(JsonNode.DeepEquals(expected, update["payload"]!["content"]));
        Assert.Equal("Review notes", latest.Text);
        Assert.Equal("original", original.Payload["content"]![1]!["metadata"]!["source"]!.GetValue<string>());
    }

    [Fact]
    public void AddingTextToMediaOnlyTaskPreservesTheMedia()
    {
        var task = Fixture();
        task.Payload["content"] = JsonNode.Parse("""[{"type":"image","mediaId":"image-1"}]""");
        var draft = ScheduledTaskDraft.FromTask(task);
        draft.Text = "Describe the image";

        var content = draft.UpdateRequest(task, task)["payload"]!["content"]!.AsArray();

        Assert.Equal(2, content.Count);
        Assert.True(JsonNode.DeepEquals(task.Payload["content"]![0], content[0]));
        Assert.Equal("Describe the image", content[1]!["text"]!.GetValue<string>());
        Assert.Single(task.Payload["content"]!.AsArray());
    }

    [Theory]
    [InlineData("another-model")]
    [InlineData("")]
    public void ModelOnlyEditOfMediaOnlyTaskPreservesContent(string model)
    {
        var task = Fixture();
        task.Payload["content"] = JsonNode.Parse("""
            [{"type":"image","mediaId":"image-1"},
             {"type":"file","mediaId":"file-1","metadata":{"source":"notes"}}]
            """);
        var draft = ScheduledTaskDraft.FromTask(task);
        draft.Model = model;
        var expected = (JsonObject)task.Payload.DeepClone();
        if (string.IsNullOrEmpty(model)) expected.Remove("model");
        else expected["model"] = model;

        var update = draft.UpdateRequest(task, task);

        Assert.Equal(string.Empty, draft.Text);
        Assert.True(JsonNode.DeepEquals(expected, update["payload"]));
        Assert.Equal("saved-model", task.Payload["model"]!.GetValue<string>());
        Assert.Single(update);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void TextEditStillRejectsBlankInstructions(string text)
    {
        var task = Fixture();
        var draft = ScheduledTaskDraft.FromTask(task);
        draft.Text = text;
        draft.Model = "another-model";

        var error = Assert.Throws<InvalidOperationException>(() => draft.UpdateRequest(task, task));

        Assert.Equal("Enter a reminder or instructions.", error.Message);
        Assert.Equal("Review notes\n\nUse bullets", task.Text);
    }

    [Theory]
    [InlineData("""[{"type":"text","text":"First"},{"type":"image","mediaId":"image-1"},{"type":"text","text":"Second"}]""")]
    [InlineData("""[{"type":"text","text":"First","metadata":{"source":"notes"}},{"type":"text","text":"Second"}]""")]
    public void AmbiguousTextEditIsRejectedWithoutPreventingModelOnlyChanges(string content)
    {
        var task = Fixture();
        task.Payload["content"] = JsonNode.Parse(content);
        var draft = ScheduledTaskDraft.FromTask(task);
        draft.Text = "Replacement";

        var error = Assert.Throws<InvalidOperationException>(() => draft.UpdateRequest(task, task));

        Assert.Contains("multiple text parts", error.Message, StringComparison.Ordinal);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(content), task.Payload["content"]));

        draft.Text = task.Text;
        draft.Model = "another-model";
        var update = draft.UpdateRequest(task, task);

        Assert.True(JsonNode.DeepEquals(task.Payload["content"], update["payload"]!["content"]));
        Assert.Equal("another-model", update["payload"]!["model"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("2030-11-03T05:30:00Z", "2030-11-03T06:30:00Z")]
    [InlineData("2030-01-02T14:00:01Z", "2030-01-02T14:00:59Z")]
    [InlineData("2030-01-02T14:00:00.001Z", "2030-01-02T14:00:00.002Z")]
    public void ScheduleConflictUsesExactInstant(string before, string after)
    {
        var original = Fixture() with { Schedule = new TaskSchedule { Timezone = "America/New_York", DueAt = DateTimeOffset.Parse(before, System.Globalization.CultureInfo.InvariantCulture) } };
        var latest = original with { Schedule = original.Schedule with { DueAt = DateTimeOffset.Parse(after, System.Globalization.CultureInfo.InvariantCulture) } };
        var draft = ScheduledTaskDraft.FromTask(original);
        draft.LocalDateTime = draft.LocalDateTime.AddDays(1);

        Assert.Throws<InvalidOperationException>(() => draft.UpdateRequest(original, latest));
    }

    [Fact]
    public void ConflictingTextAndTerminalTasksCannotBeUpdated()
    {
        var original = Fixture();
        var latest = original with { Payload = (JsonObject)original.Payload.DeepClone() };
        latest.Payload["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "AI changed it" });
        var draft = ScheduledTaskDraft.FromTask(original);
        draft.Text = "Local edit";

        Assert.Throws<InvalidOperationException>(() => draft.UpdateRequest(original, latest));
        Assert.Throws<InvalidOperationException>(() => draft.UpdateRequest(original, original with { Status = "completed" }));
    }
}
