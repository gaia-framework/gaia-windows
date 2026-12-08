using GaiaDesktop.Shared.Models.Notifications;
using GaiaDesktop.Shared.ViewModels.Pages;
using System.Text.Json.Nodes;
using Xunit;

namespace GaiaDesktop.Tests.Workflows;

public sealed class WorkflowDraftEditorTests
{
    [Fact]
    public void RemovingAGroupedStepKeepsItsGroupEditable()
    {
        var model = new WorkflowsPageViewModel(null!)
        {
            Draft = """
                {"entry":"first","nodes":[{"id":"first"},{"id":"last"}],"edges":[],
                 "groups":[{"id":"dispatch","label":"Dispatch","nodeIds":["first","last"],"collapsed":true}]}
                """
        };
        model.RemoveStep("first");
        var draft = WorkflowDraftEditor.Parse(model.Draft);
        var group = WorkflowStepGroups.Read(draft)[0];
        Assert.Equal("""["last"]""", group["nodeIds"]!.ToJsonString());
        Assert.True(WorkflowStepGroups.Save(draft, "dispatch", "Last step", WorkflowStepGroups.Members(group)));
    }

    [Fact]
    public void EditingAndRemovingGroupsPreservesTheExecutableGraph()
    {
        var graph = WorkflowDraftEditor.Parse("""
            {"entry":"input","nodes":[{"id":"input"},{"id":"check"},{"id":"done"}],"edges":[{"from":"input","to":"check"}],
             "groups":[{"id":"existing","label":"Checks","nodeIds":["check"],"collapsed":true}]}
            """);
        var original = graph.DeepClone().AsObject();
        Assert.True(WorkflowStepGroups.Save(graph, null, " Dispatch ", new HashSet<string> { "done", "input" }));
        var added = WorkflowStepGroups.Read(graph)[^1];
        var id = added["id"]!.ToString();
        Assert.Equal("Dispatch", added["label"]!.ToString());
        Assert.Equal("""["input","done"]""", added["nodeIds"]!.ToJsonString());
        Assert.False(WorkflowStepGroups.Save(graph, id, "Overlap", new HashSet<string> { "check" }));
        Assert.False(WorkflowStepGroups.Save(graph, id, "Missing", new HashSet<string> { "removed" }));
        Assert.True(WorkflowStepGroups.Save(graph, id, "Deliver", new HashSet<string> { "done" }));
        Assert.True(WorkflowStepGroups.Remove(graph, id));
        Assert.True(JsonNode.DeepEquals(original, graph));
    }

    [Fact]
    public void TerminalHeadersOccupyTheWholeCardAndRoutedHeadersLeaveRoomForPorts()
    {
        Assert.Equal(WorkflowDiagramLayout.CardHeight(0), WorkflowDiagramLayout.CardHeaderHeight(0));
        Assert.Equal(WorkflowDiagramLayout.HeaderHeight, WorkflowDiagramLayout.CardHeaderHeight(2));
        Assert.Equal(78, WorkflowDiagramLayout.PortY(0));
        Assert.Equal(106, WorkflowDiagramLayout.PortY(1));
    }

    [Fact]
    public void MovingAMobileLayoutPreservesSignedFractionalCoordinatesAndMetadata()
    {
        var graph = WorkflowDraftEditor.NewGraph();
        graph["layout"] = JsonNode.Parse("""{"result":{"x":-50.5,"y":-21.75,"group":"review"}}""");
        var point = WorkflowGraphProjection.Read(graph).Nodes.Single(node => node.Id == "result");
        Assert.False(WorkflowGraphProjection.Move(graph, point.Id, point.X, point.Y));
        Assert.True(WorkflowGraphProjection.Move(graph, point.Id, point.X - 16, point.Y));
        var saved = graph["layout"]!["result"]!;
        Assert.Equal(-66.5, saved["x"]!.GetValue<double>());
        Assert.Equal(-21.75, saved["y"]!.GetValue<double>());
        Assert.Equal("review", saved["group"]!.ToString());
    }

    [Theory]
    [InlineData("condition", "when", "boolean")]
    [InlineData("notification", "title", "string")]
    [InlineData("forEach", "items", "array")]
    [InlineData("subworkflow", "input", "json")]
    [InlineData("output", "value", "json")]
    [InlineData("decision", "prompt", null)]
    public void InspectorPreservesTheExpressionShapeForTypedNodeFields(string kind, string name, string? type)
    {
        Assert.Equal(type, WorkflowDraftEditor.ExpressionFieldType(kind, name));
    }

    [Fact]
    public void AutomaticLayoutStartsAtEntryAndPlacesBranchesAboveAndBelowTheirMerge()
    {
        var graph = JsonNode.Parse("""
            {"entry":"gate","nodes":[{"id":"end"},{"id":"yes"},{"id":"no"},{"id":"gate"}],
             "edges":[{"from":"gate","to":"yes"},{"from":"gate","to":"no"},{"from":"no","to":"end"},{"from":"yes","to":"end"}]}
            """)!.AsObject();
        var points = WorkflowDiagramLayout.Arrange(graph);

        Assert.True(points["gate"].X < points["yes"].X);
        Assert.True(points["yes"].X < points["end"].X);
        Assert.Equal(points["yes"].X, points["no"].X);
        Assert.True(points["yes"].Y < points["gate"].Y);
        Assert.True(points["no"].Y > points["end"].Y);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(1)]
    public void CloseCardsKeepTheirConnectionInsideTheAvailableGap(double gap)
    {
        var source = new WorkflowCardBounds(0, 0, 224, 100);
        var target = new WorkflowCardBounds(source.Right + gap, 0, 224, 100);
        var start = new WorkflowPoint(source.Right, 78);
        var end = new WorkflowPoint(target.X, 31);
        WorkflowCardBounds[] cards = [source, target];

        var path = WorkflowWireRouter.Route(start, end, cards);

        Assert.Equal(start, path[0]);
        Assert.Equal(end, path[^1]);
        for (var i = 1; i < path.Count; i++)
            Assert.DoesNotContain(cards, card => WorkflowWireRouter.Intersects(path[i - 1], path[i], card));
    }

    [Theory]
    [InlineData(60, 760)]
    [InlineData(760, 60)]
    public void ConnectorsAvoidEveryCardIncludingBackwardRoutes(double sourceX, double targetX)
    {
        var source = new WorkflowCardBounds(sourceX, 90, 224, 130);
        var target = new WorkflowCardBounds(targetX, 90, 224, 90);
        var blocker = new WorkflowCardBounds(410, 56, 224, 170);
        WorkflowCardBounds[] cards = [source, target, blocker];
        var start = new WorkflowPoint(source.Right, source.Y + 78);
        var end = new WorkflowPoint(target.X, target.Y + 31);

        var path = WorkflowWireRouter.Route(start, end, cards);

        Assert.Equal(start, path[0]);
        Assert.Equal(end, path[^1]);
        Assert.True(path.Count >= 4);
        for (var i = 1; i < path.Count; i++)
        {
            Assert.True(path[i].X == path[i - 1].X || path[i].Y == path[i - 1].Y);
            Assert.DoesNotContain(cards, rect => WorkflowWireRouter.Intersects(path[i - 1], path[i], rect));
        }
    }

    [Fact]
    public void MovingAndReconnectingPreserveGroupAndEdgeMetadata()
    {
        var graph = WorkflowDraftEditor.NewGraph();
        var gate = WorkflowDraftEditor.NewStep("decision");
        WorkflowDraftEditor.InsertBefore(graph, gate, "result");
        var id = gate["id"]!.ToString();
        graph["groups"] = JsonNode.Parse("""[{"id":"approval","label":"Approval","nodeIds":["result"],"collapsed":true}]""");
        var edge = graph["edges"]!.AsArray().OfType<JsonObject>().First();
        edge["annotation"] = "keep me";
        var snapshot = WorkflowGraphProjection.Read(graph);
        var position = snapshot.Nodes.Single(node => node.Id == id);
        Assert.False(WorkflowGraphProjection.Move(graph, id, position.X, position.Y));
        Assert.True(WorkflowGraphProjection.Move(graph, id, 340, 120));
        WorkflowGraphProjection.Route(graph, id, edge["outcome"]!.ToString(), "result");
        Assert.Equal("keep me", edge["annotation"]!.ToString());
        Assert.Equal(340, graph["layout"]![id]!["x"]!.GetValue<double>());
        Assert.True(graph["groups"]![0]!["collapsed"]!.GetValue<bool>());
    }

    [Fact]
    public void InsertingADecisionPreservesLayoutAndBothOutcomes()
    {
        var graph = WorkflowDraftEditor.NewGraph();
        graph["layout"] = JsonNode.Parse("""{"result":{"x":45,"y":110}}""");
        var decision = WorkflowDraftEditor.NewStep("decision");
        WorkflowDraftEditor.InsertBefore(graph, decision, "result");
        Assert.Equal(decision["id"]!.ToString(), graph["entry"]!.ToString());
        var edges = graph["edges"]!.AsArray();
        Assert.Equal(["approve", "reject"], edges.Select(x => x!["outcome"]!.ToString()));
        Assert.All(edges, edge => Assert.Equal("result", edge!["to"]!.ToString()));
        Assert.Equal(45, graph["layout"]!["result"]!["x"]!.GetValue<int>());

        WorkflowDraftEditor.InsertBefore(graph, WorkflowDraftEditor.NewStep("timer"), "result");
        Assert.Single(edges, edge => edge!["to"]!.ToString() == "result");
    }

    [Fact]
    public void WorkflowPushTargetsAreScopedToTheCanonicalExecutionPath()
    {
        var id = Guid.NewGuid().ToString();
        var target = AppNotificationTarget.Parse(new JsonObject { ["url"] = "/workflow-executions/" + id }.ToJsonString());
        Assert.Equal("workflow_run", target.Kind);
        Assert.Equal(id, target.TargetId);
        Assert.Equal(AppNotificationTarget.NotificationsFeed, AppNotificationTarget.Parse("""{"url":"/workflow-executions/../settings"}"""));
    }
}
