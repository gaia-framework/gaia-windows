using System.Net;
using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Media;
using Gaia.Sdk.Core;
using GaiaDesktop.Services.Chat;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.Models.Chat.Interactive;
using GaiaDesktop.Shared.ViewModels;

namespace GaiaDesktop.Tests;

public sealed class InteractiveAnswerTests
{
    private static AnswerNode Node(string id, string kind = "text", string value = "", string parent = "", int items = 0) =>
        new(id, parent, kind, id, value, [.. Enumerable.Range(0, items).Select(i => new AnswerItem($"label{i}", $"{i}", ""))]);

    private static MessageContentItem Call(string id, params AnswerNode[] nodes) => CallData(id, new { version = 2, title = "Trip", nodes });

    private static MessageContentItem CallData(string id, object value) => new()
    {
        Type = "tool_invocation", FunctionName = "present_ui", ToolId = "interactiveAnswers",
        ToolInvocationId = id, Status = "completed", DisplayResult = JsonSerializer.SerializeToElement(new { value }, GaiaJson.Options)
    };

    private static ChatMessageViewModel Message(params MessageContentItem[] items) =>
        new(new ChatMessageDto { Id = "message", Role = "assistant", ConversationId = "chat", Content = [.. items] });

    [Fact]
    public void OnlyExactCompletedResultsCanRender()
    {
        var call = Call("id", Node("amount", "metric", "=5*30"));
        var result = call.DisplayResult;
        Assert.NotNull(AnswerDocument.Parse(call));
        call.Status = "started";
        Assert.Null(AnswerDocument.Parse(call));
        call.Status = "completed";
        call.FunctionName = "present_ui_extra";
        Assert.Null(AnswerDocument.Parse(call));
        call.FunctionName = "present_ui";
        call.ToolId = "untrusted";
        Assert.Null(AnswerDocument.Parse(call));
        call.ToolId = "interactiveAnswers";
        call.DisplayArguments = result;
        call.DisplayResult = null;
        Assert.Null(AnswerDocument.Parse(call));
        var value = result!.Value.GetProperty("value");
        call.DisplayResult = JsonSerializer.SerializeToElement(new { value, redactions = new[] { call.ToolInvocationId } });
        Assert.Null(AnswerDocument.Parse(call));
        call.DisplayResult = JsonSerializer.SerializeToElement(new { value, collapsed = false });
        Assert.Null(AnswerDocument.Parse(call));
        call.DisplayResult = JsonSerializer.SerializeToElement(new { value, redactions = Array.Empty<string>(), collapsed = Array.Empty<string>() });
        call.PendingApproval = new();
        Assert.Null(AnswerDocument.Parse(call));
        call.PendingApproval = null;
        Assert.NotNull(AnswerDocument.Parse(call));
    }

    [Fact]
    public void RejectsUntrustedTreesAndRawProtocol()
    {
        Assert.Null(AnswerDocument.Parse(Call("x", Node("root"))));
        Assert.Null(AnswerDocument.Parse(Call("x", Node("constructor"))));
        Assert.Null(AnswerDocument.Parse(Call("x", Node("x"), Node("x"))));
        Assert.Null(AnswerDocument.Parse(Call("x", Node("x"), Node("y", parent: "x"))));
        Assert.Null(AnswerDocument.Parse(Call("x", Node("x", "HTML"))));
        Assert.Null(AnswerDocument.Parse(Call("x", Node("x", "slider", "0|1|2|1"))));
        Assert.Null(AnswerDocument.Parse(Call("x", Node("x", "slider", "1|1|2|2"))));
        Assert.Null(AnswerDocument.Parse(Call("x", Node("x", "slider", "0|0|1000001|1"))));
        Assert.NotNull(AnswerDocument.Parse(Call("x", Node("x", "slider", "0|0|1000000|1"))));
        Assert.NotNull(AnswerDocument.Parse(Call("x", Node("x", "slider", "0|0|0.3|0.3"))));
        Assert.Null(AnswerDocument.Parse(Call("x", Node("x", "button", "create_tasks"))));
        Assert.Null(AnswerDocument.Parse(Call("x", Node("x", "pie", items: 17))));
        Assert.Null(AnswerDocument.Parse(CallData("x", new { version = 2, title = "ok", nodes = new[] { Node("x") }, action = "launch" })));
        Assert.Null(AnswerDocument.Parse(Call("x", [.. Enumerable.Range(0, 7).Select(i => Node($"x{i}", "row", parent: i == 0 ? "" : $"x{i - 1}"))])));
        Assert.Null(AnswerDocument.Parse(Call("x", [.. Enumerable.Range(0, 49).Select(i => Node($"x{i}"))])));
        Assert.Null(AnswerDocument.Parse(Call("x", [.. Enumerable.Range(0, 9).Select(i => Node($"x{i}", "table", items: 16))])));
        Assert.Null(AnswerDocument.Parse(Call("x", [.. Enumerable.Range(0, 14).Select(i => Node($"x{i}", value: new string('東', 700)))])));
    }

    [Fact]
    public void StatusFreeUpdateKeepsTheCompletedDisplay()
    {
        var call = Call("x", Node("original"));
        var update = Call("x", Node("partial"));
        update.Status = null;
        var reconciler = new ToolInvocationReconciler();

        Assert.True(reconciler.Merge(call, update, "run", 2));
        Assert.Equal("original", Assert.Single(AnswerDocument.Parse(call)!.Nodes).Id);

        update.Status = "completed";
        Assert.True(reconciler.Merge(call, update, "run", 3));
        Assert.Equal("partial", Assert.Single(AnswerDocument.Parse(call)!.Nodes).Id);
    }

    [Fact]
    public void CompletionWithoutDisplayCannotPromoteEarlyData()
    {
        var call = Call("x", Node("amount", "slider", "5|0|10|1"));
        call.Status = "started";
        var message = Message(call);
        var update = Call("x", Node("fake"));
        update.DisplayResult = null;
        var reconciler = new ToolInvocationReconciler();
        reconciler.Merge(call, update, "run", 2);
        Assert.Null(Assert.Single(message.Answers).Document);
        update.DisplayResult = Call("x", Node("amount")).DisplayResult;
        update.PendingApproval = new();
        reconciler.Merge(call, update, "run", 3);
        Assert.Empty(message.Answers);
    }

    [Fact]
    public void LegacyChecklistAndBarsUseTheirOwnSchema()
    {
        object Section(string kind, string value) => new
        {
            version = 1, title = "Trip",
            sections = new[] { new { kind, heading = "Items", items = new[] { new { label = "A", detail = "", value }, new { label = "B", detail = "", value } } } }
        };

        Assert.Equal("section0", AnswerDocument.Parse(CallData("x", Section("checklist", "")))!.Nodes[0].Id);
        Assert.NotNull(AnswerDocument.Parse(CallData("x", Section("bars", "2.5"))));
        Assert.Null(AnswerDocument.Parse(CallData("x", Section("bars", "-1"))));
        Assert.Null(AnswerDocument.Parse(CallData("x", Section("quiz", ""))));
    }

    [Fact]
    public void StreamingAndSavedMessagesRespectCumulativeLimitsAndDisjointReferences()
    {
        var call = Call("one", Node("rate", "slider", "20|10|60|5"));
        call.Status = "started";
        var message = Message(call);
        Assert.Empty(message.Answers);
        var reconciler = new ToolInvocationReconciler();
        reconciler.Merge(call, Call("one", Node("rate", "slider", "20|10|60|5")), "run", 2);
        Assert.Single(message.Answers).Change("rate", "40");
        message.Content.Add(Call("two", Node("total", "metric", "=10+15")));
        Assert.Equal(2, Assert.Single(message.Answers).Parts.Count);
        Assert.Equal("40", message.Answers[0].Inputs["rate"]);
        message.Content.Add(Call("three", Node("outer", "metric", "={rate}")));
        Assert.Equal(2, message.Answers.Count);
        message.Content.Add(Call("four", Node("rate", "metric", "=1")));
        message.Content.Add(Call("five", Node("last")));
        Assert.Contains("omitted", message.Answers[^1].Fallback, StringComparison.Ordinal);

        static MessageContentItem Batch(string id, int count, int size = 0, int items = 0) =>
            Call(id, [.. Enumerable.Range(0, count).Select(i => Node($"{id}{i}", value: new string('x', size), items: items))]);
        Assert.Contains("omitted", Message(Batch("a", 40), Batch("b", 25)).Answers[^1].Fallback, StringComparison.Ordinal);
        Assert.Contains("omitted", Message(Batch("a", 8, items: 16), Batch("b", 4, items: 16)).Answers[^1].Fallback, StringComparison.Ordinal);
        Assert.Contains("omitted", Message(Batch("a", 23, 700), Batch("b", 23, 700)).Answers[^1].Fallback, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("=6*{rate}+7*{food}", "940")]
    [InlineData("= ( {total} - .5 ) / -2", "-469.75")]
    [InlineData("={checked} - 1", "0")]
    [InlineData("=+2*-3 - (-4)", "-2")]
    [InlineData("=1/0", "—")]
    [InlineData("={cycle}", "—")]
    [InlineData("=({rate}", "—")]
    [InlineData("={hostile}", "—")]
    [InlineData("=1; run()", "—")]
    [InlineData("Budget {total}", "Budget 940")]
    public void ResolvesOnlyBoundedArithmeticAndText(string expression, string expected)
    {
        var doc = AnswerDocument.Parse(Call("one", Node("rate", "input", "110"), Node("food", "slider", "40|10|90|5"),
            Node("total", "metric", "=6*{rate}+7*{food}"), Node("checked", "checkbox", "true"), Node("cycle", "metric", "={cycle}"),
            Node("hostile", "input", "=1+1"), Node("output", "metric", expression)))!;
        Assert.Equal(expected, new AnswerBindings(doc, new Dictionary<string, string>()).Resolve(doc.Nodes[^1]).Value);
    }

    [Fact]
    public void VoiceAndRealtimeMetadataSuppressPreviouslyRenderedAnswers()
    {
        var call = Call("one", Node("notes", "input"));
        var message = Message(call);
        Assert.Single(message.Answers);
        message.UpdateFromDto(new ChatMessageDto
        {
            Id = "message", Role = "assistant", ConversationId = "chat", Content = [call],
            Voice = new() { SessionId = "voice", Kind = "spoken" }
        });
        Assert.Empty(message.Answers);

        var realtime = Message(call);
        realtime.RealtimeSessionId = "live";
        Assert.Empty(realtime.Answers);
    }

    [Fact]
    public void UnchangedReplaysAndTrailingTextRetainControlsButChangedContentRebuilds()
    {
        var message = Message(Call("one", Node("notes", "input"), Node("list", "checklist", items: 2)));
        var answers = message.Answers;
        var answer = Assert.Single(answers);
        answer.Change("notes", "Local notes");
        Assert.False(answer.HasChoices);
        answer.Change("list", "01");
        Assert.True(answer.HasChoices);

        message.Content.Add(new() { Type = "text", Text = "Trailing text" });
        Assert.Same(answers, message.Answers);
        message.Content = [Call("one", Node("notes", "input"), Node("list", "checklist", items: 2))];
        Assert.Same(answers, message.Answers);
        message.Content = [Call("one", Node("notes", "input"), Node("list", "checklist", items: 3))];
        var replacement = Assert.Single(message.Answers);
        Assert.NotSame(answer, replacement);
        Assert.Equal("Local notes", replacement.Inputs["notes"]);
        Assert.False(replacement.HasChoices);
    }

    [Fact]
    public void ChangedReplayCannotConvertFreeTextIntoSavedSelection()
    {
        var original = Message(Call("one", Node("private", "input")));
        var answer = Assert.Single(original.Answers);
        answer.Change("private", "true");
        original.Content = [Call("one", Node("private", "checkbox"))];
        Assert.Empty(Assert.Single(original.Answers).Inputs);
        original.Id = "different-message";
        Assert.Empty(Assert.Single(original.Answers).Inputs);
    }

    [Fact]
    public void SavedChoicesAreOnlyValidatedScalarsAndIndexes()
    {
        var slider = Node("rate", "slider", "40|10|90|5");
        var options = Node("city", "options", items: 3);
        var list = Node("todo", "checklist", items: 2);
        var values = AnswerChoices.Encode([slider, options, list, Node("secret", "input"), Node("date", "date"), Node("quiz", "quiz")],
            new Dictionary<string, string> { ["rate"] = "45", ["city"] = "2", ["todo"] = "10", ["secret"] = "private", ["date"] = "2026", ["quiz"] = "answer" });
        Assert.Equal(3, values.Count);
        Assert.Null(AnswerChoices.Decode(slider, "47"));
        Assert.Null(AnswerChoices.Decode(slider, "045"));
        Assert.Null(AnswerChoices.Decode(options, "9"));
        Assert.Null(AnswerChoices.Decode(list, "101"));
        Assert.Equal("01", AnswerChoices.Carry(list, list with { Items = [.. list.Items.Reverse()] }, "10"));
        Assert.Equal("Tokyo", AnswerChoices.Carry(options, options with { Items = [new("label2", "Tokyo", "")] }, "2"));
        Assert.Null(AnswerChoices.Carry(slider, slider with { Value = "30|10|90|5" }, "45"));
    }

    [Fact]
    public void SavedIndexesAndSliderValuesRequireCanonicalSpelling()
    {
        var choice = Node("city", "select", items: 2);
        Assert.Equal("1", AnswerChoices.Decode(choice, "1"));
        Assert.Null(AnswerChoices.Decode(choice, "01"));
        Assert.Null(AnswerChoices.Decode(choice, "+1"));

        var slider = Node("rate", "slider", "0|0|1|0.1");
        Assert.Equal("0.3", AnswerChoices.Decode(slider, "0.3"));
        Assert.Null(AnswerChoices.Decode(slider, "0.30"));
        Assert.Null(AnswerChoices.Decode(slider, "NaN"));
        Assert.Null(AnswerChoices.Decode(slider, "1.1"));
    }

    [Fact]
    public void RevisionsRetainOnlySelectionsWithUniqueLabelsOnBothSides()
    {
        var options = Node("city", "options", items: 2);
        var duplicate = options with { Items = [.. options.Items, new("label0", "2", "")] };
        Assert.Null(AnswerChoices.Carry(duplicate, options, "0"));
        Assert.Null(AnswerChoices.Carry(options, duplicate, "0"));

        var list = options with { Kind = "checklist" };
        var repeated = duplicate with { Kind = "checklist" };
        Assert.Equal("01", AnswerChoices.Carry(repeated, list, "111"));
        Assert.Equal("010", AnswerChoices.Carry(list, repeated, "11"));
        Assert.Null(AnswerChoices.Carry(list, repeated, "10"));
        Assert.Null(AnswerChoices.Carry(repeated, list, "x10"));
    }

    [Fact]
    public void RewordedSliderKeepsOnlyValidSelectionsOnTheSameScale()
    {
        var before = Node("foodPerDay", "slider", "60|20|120|5") with { Label = "Daily Food · USD per day" };
        var after = before with { Label = "Daily food · USD" };

        Assert.Equal("70", AnswerChoices.Carry(before, after, "70"));
        Assert.Null(AnswerChoices.Carry(before, after, "73"));
        Assert.Null(AnswerChoices.Carry(before, after with { Id = "fare" }, "70"));
        Assert.Null(AnswerChoices.Carry(before, after with { Value = "50|20|120|5" }, "70"));
        Assert.Null(AnswerChoices.Carry(before, after with { Value = "60|10|120|5" }, "70"));
        Assert.Null(AnswerChoices.Carry(before, after with { Value = "60|20|150|5" }, "70"));
        Assert.Null(AnswerChoices.Carry(before, after with { Value = "60|20|120|10" }, "70"));

        var checkbox = Node("pass", "checkbox", "false") with { Label = "Rail pass" };
        Assert.Null(AnswerChoices.Carry(checkbox, checkbox with { Label = "Museum pass" }, "true"));
    }

    [Fact]
    public async Task RestoresPriorRevisionRetainsPendingEditsAndRequiresExplicitConflictResolution()
    {
        var rate = Node("rate", "slider", "40|10|90|5") with { Label = "Daily rate" };
        var before = Message(Call("old", rate));
        var after = Message(CallData("new", new { version = 2, title = "Update", revises = "previous",
            nodes = new[] { rate with { Label = "Rate per day" }, Node("city", "input") } }));
        InteractiveAnswerViewModel.Link([before, after]);
        var answer = Assert.Single(after.Answers);
        Assert.Same(answer, Assert.Single(before.Answers).Newer);
        var client = new Storage();
        answer.Change("city", "Local notes");
        await answer.LoadAsync(() => client);
        Assert.Equal("55", answer.Inputs["rate"]);
        Assert.Equal("Choices changed elsewhere.", answer.Status);
        Assert.Single(client.Attempts);
        Assert.Equal("55", client.Attempts[0].Values["rate"]);
        Assert.False(client.Attempts[0].Values.ContainsKey("city"));
        answer.Change("rate", "75");
        await answer.RetryAsync();
        Assert.Equal("65", answer.Inputs["rate"]);
        Assert.Equal("Local notes", answer.Inputs["city"]);
        Assert.Single(client.Attempts);
    }

    private sealed class Storage : IAnswerStateClient
    {
        public List<AnswerState> Attempts { get; } = [];
        public Task<AnswerState> GetAsync(AnswerKey key) =>
            Task.FromResult(key.Invocation == "old" ? new AnswerState(4, new() { ["rate"] = "55" }) :
                Attempts.Count == 0 ? new(0, []) : new(2, new() { ["rate"] = "65" }));

        public Task<AnswerState> PutAsync(AnswerKey key, AnswerState state)
        {
            Attempts.Add(state);
            throw new GaiaApiException("conflict", HttpStatusCode.Conflict);
        }
    }

    [Fact]
    public void PresentationCannotBeInheritedByOrdinaryToolsOrAssistantRuns()
    {
        string[] names = ["present_ui", "interactiveAnswers", " present_ui ", "lookup"];
        Assert.Equal(["lookup"], InteractiveTools.RunNames(names, true, new() { Settings = new() }));
        Assert.Equal(["present_ui"], InteractiveTools.RunNames(names, false, new() { Settings = new(), Interactive = true }));
        Assert.Empty(InteractiveTools.RunNames(names, true, new() { Settings = new(), SuppressClientTools = true, Interactive = true }));
        Assert.NotEqual(InteractiveSession.PreferenceKey("host", "a"), InteractiveSession.PreferenceKey("host", "b"));
        Assert.NotEqual(InteractiveSession.PreferenceKey("host", "a"), InteractiveSession.PreferenceKey("other", "a"));
    }

    [Theory]
    [InlineData("https://cdn.example/a", "image/png", true)]
    [InlineData("http://cdn.example/a", "image/png", false)]
    [InlineData("https://name@cdn.example/a", "image/png", false)]
    [InlineData("file:///local", "image/png", false)]
    [InlineData("https://cdn.example/a", "image/svg+xml", false)]
    [InlineData("https://cdn.example/a", "audio/mp3", false)]
    public void OnlyTrustedLibraryTypesCanOpen(string url, string mime, bool expected)
    {
        var item = new MediaDto { Type = "image", Status = "ready", MimeType = mime, SignedUrl = url };
        Assert.Equal(expected, AnswerResources.Playable(item, true));
    }
}
