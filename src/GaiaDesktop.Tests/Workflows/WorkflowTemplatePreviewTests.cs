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
