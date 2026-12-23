using System.Text.Json.Nodes;
using GaiaDesktop.Shared.ViewModels.Pages;
using Xunit;

namespace GaiaDesktop.Tests.Workflows;

public sealed class WorkflowTemplatePreviewTests
{
    private const string Template = """
        {
            "format": "gaia.workflow.template",
            "formatVersion": 1,
            "name": "Readiness check",
            "definition": {
                "schemaVersion": 1,
                "entry": "result",
                "nodes": [{ "id": "result", "kind": "output", "value": { "literal": null } }],
                "edges": []
            },
            "slots": [
                { "id": "slot-1", "label": "result · value.literal", "type": "json", "path": ["nodes", "0", "value", "literal"] }
            ]
        }
        """;

    private const string TeamTemplate = """
        {
          "format":"gaia.workflow.template","formatVersion":1,"name":"Check",
          "definition":{"schemaVersion":1,"nodes":[{"id":"verify","kind":"agent"}],"edges":[]},
          "slots":[
            {"id":"slot-1","label":"Revision","type":"number","path":["nodes","0","teamRevision"]},
            {"id":"slot-2","label":"Prompt","type":"string","path":["nodes","0","prompt"]},
            {"id":"slot-3","label":"Team","type":"string","path":["nodes","0","teamId"]}
          ]
        }
        """;

    [Fact]
    public void ImportPairsTheSlotsByStepAndClearsOnlyTeamChoicesWhenSwitchingProjects()
    {
        var preview = WorkflowTemplatePreview.Parse(TeamTemplate);
        Assert.True(preview.RequiresTeams);
        Assert.Equal(2, preview.Fields.Count);
        var team = preview.Fields[1];
        Assert.Equal("slot-1", team.TeamRevisionSlot);
        Assert.Equal("Team for verify", team.Label);
        var selection = new WorkflowTeamBindings(preview, new(true, false,
            [new("public", "Shared", [], 7), new("personal", "Research", [], 5) { ProjectId = "p" }])
        {
            CoordinationVersion = 1
        });
        selection.Bindings["slot-2"] = "Keep this prompt";
        selection.Choose(team, Assert.Single(selection.Choices));
        Assert.Equal("public", selection.Selected(team)?.Id);
        selection.ChangeProject("p");
        Assert.Null(selection.Selected(team));
        var scoped = Assert.Single(selection.Choices, item => item.Id == "personal");
        selection.Choose(team, scoped);
        Assert.Equal(5, selection.Bindings["slot-1"]!.GetValue<int>());
        Assert.Equal("personal", selection.Bindings["slot-3"]!.GetValue<string>());
        selection.ChangeProject(null);
        Assert.Single(selection.Bindings);
        Assert.Equal("Keep this prompt", selection.Bindings["slot-2"]!.GetValue<string>());
        Assert.Throws<FormatException>(() => selection.Choose(team, scoped));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(TeamTemplate), preview.Template));
    }

    [Fact]
    public void ReopeningAReviewPageRestoresTheLastChoiceBeforeContinuing()
    {
        var preview = WorkflowTemplatePreview.Parse(TeamTemplate);
        var team = preview.Fields[1];
        var bindings = new WorkflowTeamBindings(preview, new(true, false,
            [new("first", "Review", [], 2), new("second", "Verify", [], 5)]) { CoordinationVersion = 1 });
        bindings.Choose(team, bindings.Choices[0]);
        bindings.Choose(team, bindings.Choices[1]);

        var reopened = WorkflowTemplatePreview.Parse(TeamTemplate).Fields[1];
        Assert.Equal("second", bindings.Selected(reopened)?.Id);
        Assert.Equal(5, bindings.Selected(reopened)?.Revision);
        bindings.ChangeProject("different");
        Assert.Null(bindings.Selected(reopened));
    }

    [Theory]
    [InlineData("teamRevision", "revision")]
    [InlineData("teamRevision", "teamId")]
    [InlineData("agent", "tool")]
    [InlineData("number", "string")]
    public void InvalidTeamSlotsCannotFallBackToFreeText(string from, string replacement)
    {
        Assert.Throws<FormatException>(() => WorkflowTemplatePreview.Parse(TeamTemplate.Replace(from, replacement, StringComparison.Ordinal)));
    }

    [Fact]
    public void PreviewKeepsTemplateSeparateFromReplacements()
    {
        var preview = WorkflowTemplatePreview.Parse(Template);
        Assert.Equal("Readiness check", preview.Name);
        Assert.Equal(1, preview.StepCount);
        Assert.Equal(0, preview.ConnectionCount);

        var field = Assert.Single(preview.Fields);
        Assert.Null(field.Read("null"));
        Assert.True(field.Read("""{"ready":true}""")!["ready"]!.GetValue<bool>());
        Assert.Throws<FormatException>(() => field.Read("not a JSON string"));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Template), preview.Template));
    }

    [Fact]
    public void SupportsTheMaximumNumberOfStepsAndReplacementFields()
    {
        var template = JsonNode.Parse(Template)!;
        var nodes = new JsonArray();
        var slots = new JsonArray();

        for (var i = 0; i < 256; i++)
        {
            nodes.Add(new JsonObject
            {
                ["id"] = $"notify-{i}",
                ["kind"] = "notification",
                ["title"] = new JsonObject { ["literal"] = null },
                ["body"] = new JsonObject { ["literal"] = null },
            });

            foreach (var field in new[] { "title", "body" })
            {
                slots.Add(new JsonObject
                {
                    ["id"] = $"slot-{slots.Count + 1}",
                    ["type"] = "json",
                    ["label"] = $"notify-{i} · {field}.literal",
                    ["path"] = new JsonArray("nodes", $"{i}", field, "literal"),
                });
            }
        }

        template["definition"]!["nodes"] = nodes;
        template["definition"]!["entry"] = "notify-0";
        template["slots"] = slots;

        var preview = WorkflowTemplatePreview.Parse(template.ToJsonString());
        Assert.Equal(256, preview.StepCount);
        Assert.Equal("slot-512", preview.Fields[^1].Id);
    }

    [Theory]
    [InlineData("gaia.workflow.template", "workflow")]
    [InlineData("\"formatVersion\": 1", "\"formatVersion\": 2")]
    [InlineData("\"formatVersion\": 1", "\"formatVersion\": 1, \"formatVersion\": 1")]
    [InlineData("slot-1", "slot-2")]
    [InlineData("\"json\"", "\"unknown\"")]
    [InlineData("\"nodes\", \"0\"", "null, \"0\"")]
    public void RejectsMalformedTemplatesBeforeImport(string source, string replacement)
    {
        var invalid = Template.Replace(source, replacement, StringComparison.Ordinal);
        Assert.Throws<FormatException>(() => WorkflowTemplatePreview.Parse(invalid));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("9007199254740992")]
    public void ReplacementsUseTheExpectedTypeAndSafeVersionRange(string invalid)
    {
        var version = new WorkflowTemplateField("slot-1", "Version", "number");
        Assert.Throws<FormatException>(() => version.Read(invalid));
        Assert.Equal(3L, version.Read("3")!.GetValue<long>());

        var text = new WorkflowTemplateField("slot-2", "Prompt", "string");
        Assert.Equal("3", text.Read("3")!.GetValue<string>());
        Assert.Throws<FormatException>(() => text.Read("   "));
    }
}
