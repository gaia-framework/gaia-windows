using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Models.ConnectedDevices;
using Gaia.Sdk.Watchers;
using Gaia.Sdk.Workflows;
using GaiaDesktop.Shared.ViewModels.Pages;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace GaiaDesktop.Tests.Workflows;

public sealed class WorkflowCatalogTests
{
    private static readonly WorkflowCapabilities Capabilities = new([new("native", "native")], "native", ["output", "tool"]);

    [Fact]
    public async Task InvalidLocalBindingsFailBeforeCreatingTheWorkflow()
    {
        using var http = new HttpClient(new PagesHandler());
        var model = new WorkflowsPageViewModel(new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh()))
        {
            Name = "Review",
            Draft = WorkflowDraftEditor.Show(WorkflowDraftEditor.NewGraph()),
            ResourceBindings = "{"
        };

        await Assert.ThrowsAnyAsync<JsonException>(() => model.SaveAsync(CancellationToken.None));
        Assert.Null(model.Current);
        Assert.Equal("{", model.ResourceBindings);
    }

    [Theory]
    [InlineData("", "{ }", false)]
    [InlineData("Release check", "{}", true)]
    [InlineData("", "{\"service\":\"linked\"}", true)]
    [InlineData("", "{", true)]
    public void BlankGraphPreservesOtherUnsavedDraftFields(string name, string bindings, bool expected)
    {
        using var http = new HttpClient();
        var model = new WorkflowsPageViewModel(new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh()))
        {
            Name = name,
            ResourceBindings = bindings,
            Draft = ""
        };

        Assert.Equal(expected, model.HasUnsavedChanges());
    }

    [Theory]
    [InlineData("watcher", "per-item", "check", "check")]
    [InlineData("watcher", "per-item", null, null)]
    [InlineData("watcher", null, null, "delivery")]
    [InlineData("watcher", "per-match", null, "delivery")]
    public void WatcherLinksKeepTheCheckDistinctFromItsDelivery(string kind, string? mode, string? check, string? expected)
    {
        var source = new JsonObject { ["kind"] = kind, ["id"] = "watch", ["mode"] = mode };
        var binding = new WorkflowBinding("binding", "retired", 1, source);
        var origin = new WorkflowOrigin("binding", 3, "watch", "delivery", check);
        Assert.Equal(new WorkflowWatcherSource("watch", expected), WorkflowWatcherSource.From(origin, [binding]));
    }

    [Fact]
    public void ReceiptsRetainTheirSourceAfterBindingRemovalAndOtherSourcesNeverBecomeWatcherLinks()
    {
        var origin = new WorkflowOrigin("binding", 2, "watch", "delivery", "check");
        Assert.Equal(new WorkflowWatcherSource("watch", "check"), WorkflowWatcherSource.From(origin, []));
        var legacy = origin with { WatcherCheckId = null };
        var other = new WorkflowBinding("binding", "active", 1, new JsonObject { ["kind"] = "webhook", ["id"] = "watch" });
        Assert.Null(WorkflowWatcherSource.From(legacy, [other]));
        Assert.Null(WorkflowWatcherSource.From(legacy, []));
        other.Source["kind"] = "watcher";
        other.Source["id"] = "different";
        Assert.Null(WorkflowWatcherSource.From(legacy, [other]));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task ExactSourceUsesTheScopedDetailRouteIndependentlyOfRecentHistory(HttpStatusCode status)
    {
        using var transport = new WatcherSourceHandler(status);
        using var http = new HttpClient(transport);
        var model = new WatchersPageViewModel(new WatchersClient(http, new Endpoint(), new Token(), new Refresh()));
        var evidence = await model.ReadSourceAsync(new WorkflowWatcherSource("watch", "old-check"), CancellationToken.None);
        Assert.Equal(["/api/v1/watchers/watch", "/api/v1/watchers/watch/checks/old-check"], transport.Paths);
        Assert.Equal("watch", evidence.Watcher.Id);
        if (status == HttpStatusCode.OK)
        {
            Assert.Equal("old-check", Assert.Single(evidence.Checks).Id);
            Assert.Null(evidence.Notice);
        }
        else
        {
            Assert.Empty(evidence.Checks);
            Assert.Contains("unavailable", evidence.Notice);
        }
    }

    [Fact]
    public async Task WatcherFiltersCombineWithSearchAndSurviveRefresh()
    {
        using var http = new HttpClient(new WatcherSourceHandler(HttpStatusCode.OK));
        var model = new WatchersPageViewModel(new WatchersClient(http, new Endpoint(), new Token(), new Refresh()));
        await model.RefreshAsync(CancellationToken.None);
        Assert.Equal(2, model.Items.Count);

        model.Search = " BATTERY ";
        model.StatusFilter = "Needs attention";
        Assert.Equal("stock", Assert.Single(model.Items).Id);

        await model.RefreshAsync(CancellationToken.None);
        Assert.Equal("stock", Assert.Single(model.Items).Id);

        model.StatusFilter = "Active";
        Assert.Empty(model.Items);

        model.Search = "";
        Assert.Equal("tools", Assert.Single(model.Items).Id);
    }

    private sealed class WatcherSourceHandler(HttpStatusCode status) : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var path = request.RequestUri!.AbsolutePath;
            Paths.Add(path);
            if (path == "/api/v1/watchers")
            {
                var watchers = new[]
                {
                    new { id = "stock", name = "Battery", instruction = "Check stock", observe = new { }, status = "needs_attention" },
                    new { id = "tools", name = "Tools", instruction = "Check tools", observe = new { }, status = "active" }
                };
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { watchers }) });
            }

            if (path == "/api/v1/watchers/watch")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = JsonContent.Create(new { watcher = new { id = "watch", observe = new { }, status = "active" } })
                });
            Assert.Equal("/api/v1/watchers/watch/checks/old-check", path);
            return Task.FromResult(new HttpResponseMessage(status) {
                Content = JsonContent.Create(new { check = new { id = "old-check", scheduledAt = "2026-12-06T12:00:00Z", status = "completed" } })
            });
        }
    }

    [Fact]
    public async Task VersionsRecoverAfterALoadFailureAndRestoringKeepsThePublishedPins()
    {
        using var history = new VersionHistory();
        using var http = new HttpClient(history);
        var model = new WorkflowsPageViewModel(new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh()));
        await model.OpenAsync("flow", CancellationToken.None);
        Assert.Equal("Review", model.Name);
        Assert.Contains("Could not load", model.VersionLoadError);
        Assert.False(model.HasVersionSelection);
        Assert.False(model.HasUnsavedChanges());

        history.Fail = false;
        await model.ReloadVersionsAsync(CancellationToken.None);
        Assert.Equal([2, 1], model.Versions);
        Assert.Equal(2, model.SelectedVersion);
        model.SelectedVersion = 1;
        await model.ReloadVersionsAsync(CancellationToken.None);
        Assert.Equal(1, model.SelectedVersion);
        var old = await model.PinnedVersionAsync(CancellationToken.None);
        model.RestoreVersion(old);
        Assert.True(model.HasUnsavedChanges());
        Assert.Equal(2, model.Current?.PublishedVersion);
        Assert.Equal("", model.VersionLoadError);
    }

    [Theory]
    [InlineData("archived", 1)]
    [InlineData("active", 2)]
    public async Task KeepingAConflictingDraftPreservesAllFieldsOnReadOnlyRevisions(string status, int schema)
    {
        using var history = new VersionHistory { Fail = false };
        using var http = new HttpClient(history);
        var model = new WorkflowsPageViewModel(new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh()));
        await model.OpenAsync("flow", CancellationToken.None);
        var localGraph = model.Draft;
        model.Name = "My review";
        model.ResourceBindings = """{"account":"local"}""";
        var graph = WorkflowDraftEditor.NewGraph();
        graph["schemaVersion"] = schema;
        history.Replacement = new Workflow("flow", "Saved review", 4, 2, status, graph, new JsonObject { ["account"] = "saved" });

        await Assert.ThrowsAsync<InvalidOperationException>(() => model.SaveAsync(CancellationToken.None));
        var diff = model.ConflictChanges(Assert.IsType<Workflow>(model.Conflict));
        Assert.Contains("Saved review", diff);
        Assert.Contains("My review", diff);
        Assert.Contains("Resource binding changed: account", diff);
        model.UseRevision(keepLocalDraft: true);

        Assert.True(model.ReadOnly);
        Assert.True(model.HasUnsavedChanges());
        Assert.Equal("My review", model.Name);
        Assert.Equal(localGraph, model.Draft);
        Assert.Equal("""{"account":"local"}""", model.ResourceBindings);
        Assert.Equal(4, model.Current?.Revision);
    }

    private sealed class VersionHistory : HttpMessageHandler
    {
        public bool Fail { get; set; } = true;
        public Workflow? Replacement { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Patch && Replacement is not null)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.PreconditionFailed));
            if (path.EndsWith("/versions", StringComparison.Ordinal) && Fail)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            var graph = WorkflowDraftEditor.NewGraph();
            var v1 = WorkflowDraftEditor.NewGraph();
            v1["nodes"]![0]!["label"] = "Original result";
            object response = path switch
            {
                "/api/v1/workflow-capabilities" => Capabilities,
                "/api/v1/workflows/flow" => new { workflow = Replacement ?? new Workflow("flow", "Review", 3, 2, "active", graph) },
                "/api/v1/workflows/flow/versions" => new { versions = new[] { new WorkflowVersion(1, v1), new WorkflowVersion(2, graph) } },
                "/api/v1/workflows/flow/versions/1" => new { version = new WorkflowVersion(1, v1) },
                "/api/v1/workflows/flow/bindings" => new { bindings = Array.Empty<WorkflowBinding>() },
                "/api/v1/workflow-executions" => new WorkflowExecutionPage([], null),
                _ => throw new InvalidOperationException(path)
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(response) });
        }
    }

    [Fact]
    public async Task HistoryOffersRepeatOnlyForTheActiveUncertainOccurrence()
    {
        using var http = new HttpClient(new UncertainHistory());
        var model = new WorkflowsPageViewModel(new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh()));
        Assert.True(model.EmptyHistory);
        Assert.False(model.CanReviewStep);

        await model.InspectAsync("run", CancellationToken.None);
        Assert.True(model.HasActiveExecution);
        Assert.False(model.EmptyHistory);
        Assert.False(model.CanRepeatStep);
        model.SelectedStep = model.Steps.Single(step => step.Id == "earlier");
        Assert.Equal("View step details", model.StepActionLabel);
        Assert.False(model.CanRepeatStep);
        model.SelectedStep = model.Steps.Single(step => step.Id == "current");
        Assert.True(model.CanReviewStep);
        Assert.True(model.CanRepeatStep);
        Assert.Equal("Resolve step", model.StepActionLabel);
    }

    [Fact]
    public async Task PollingAppendsEventsAndPreservesLoadedChildPages()
    {
        using var handler = new UncertainHistory();
        using var http = new HttpClient(handler);
        var model = new WorkflowsPageViewModel(new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh()));
        await model.InspectAsync("run", CancellationToken.None);
        await model.LoadChildPageAsync(true, CancellationToken.None);
        handler.Sequence = 2;
        await model.PollAsync(CancellationToken.None);

        Assert.Equal(["?after=0", "?after=1"], handler.EventQueries);
        Assert.Equal(["child1", "child2"], model.Children.Select(child => child.Id));
        Assert.Equal("third", model.ChildCursor);
        Assert.Equal([1, 2], model.ActivityRows.Select(row => row.Sequence));
        Assert.All(model.ActivityRows, row => Assert.Equal("Progress", row.Title));
    }

    [Fact]
    public async Task HistoryUsesPublishedLabelsAndKeepsTheChosenStepOnRefresh()
    {
        using var handler = new UncertainHistory { WaitingForDecision = true };
        using var http = new HttpClient(handler);
        var model = new WorkflowsPageViewModel(new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh()));

        await model.OpenAsync("workflow", CancellationToken.None);
        Assert.Null(model.Active);
        await model.OpenHistoryAsync(CancellationToken.None);

        Assert.Equal("run", model.Active?.Id);
        Assert.Equal("Review shipment", model.SelectedStepRow?.Title);
        Assert.Equal("Waiting for your decision", model.ExecutionHeading);
        Assert.Equal("Review decision", model.StepActionLabel);
        Assert.Equal("1 of 2 recorded steps completed", model.ExecutionSummary);
        Assert.Equal("Native", WorkflowsPageViewModel.RuntimeName("native"));
        Assert.Equal("custom-queue", WorkflowsPageViewModel.RuntimeName("custom-queue"));

        model.SelectedStepRow = model.StepRows[0];
        handler.Sequence++;
        await model.PollAsync(CancellationToken.None);

        Assert.Equal("earlier", model.SelectedStep?.Id);
        Assert.Equal("View step details", model.StepActionLabel);
    }

    [Fact]
    public async Task OpeningHistoryRefreshesTheLatestRunAndPreservesAnExplicitSelection()
    {
        using var handler = new WorkspaceHandler();
        using var http = new HttpClient(handler);
        var model = new WorkflowsPageViewModel(new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh()));

        await model.OpenAsync("one", CancellationToken.None);
        Assert.Empty(model.Executions);

        handler.HasNewExecution = true;
        await model.OpenHistoryAsync(CancellationToken.None);
        Assert.Equal("latest", model.Active?.Id);

        await model.InspectAsync("previous", CancellationToken.None);
        await model.OpenHistoryAsync(CancellationToken.None);
        Assert.Equal("previous", model.Active?.Id);

        await model.OpenAsync("two", CancellationToken.None, showHistory: true);
        Assert.Equal("second", model.Active?.Id);
        Assert.Equal("two", model.Active?.WorkflowId);
    }

    [Fact]
    public async Task LateHistoryCannotSelectOrReopenThePreviousWorkflow()
    {
        using var handler = new WorkspaceHandler { HasNewExecution = true, DelayLatest = true };
        using var http = new HttpClient(handler);
        var model = new WorkflowsPageViewModel(new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh()));

        await model.OpenAsync("one", CancellationToken.None);
        var oldHistory = model.OpenHistoryAsync(CancellationToken.None);
        await handler.Requested.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await model.OpenAsync("two", CancellationToken.None, showHistory: true);
        handler.Release.SetResult();
        await oldHistory;

        Assert.Equal("two", model.Current?.Id);
        Assert.Equal("second", model.Active?.Id);
        Assert.Equal("second", Assert.Single(model.Executions).Id);
    }

    [Fact]
    public async Task ChangingWorkflowsClearsLocalValuesBeforeLoadingAuxiliaryData()
    {
        using var handler = new WorkspaceHandler { FailBindings = true };
        using var http = new HttpClient(handler);
        var model = new WorkflowsPageViewModel(new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh()));

        await model.OpenAsync("one", CancellationToken.None);
        Assert.Single(model.Bindings);
        model.Input = """{"account":"private"}""";
        model.Template = "private";

        await model.PerformAsync(token => model.OpenAsync("two", token), CancellationToken.None);
        Assert.Equal("two", model.Current?.Id);
        Assert.NotEmpty(model.Feedback);
        Assert.Empty(model.Bindings);
        Assert.Empty(model.Template);
        Assert.Equal("{}", model.Input);

        model.Input = """{"account":"second"}""";
        await model.NewAsync(CancellationToken.None);
        Assert.Equal("{}", model.Input);
    }

    [Fact]
    public async Task AcceptedImportKeepsItsReceiptWhenRefreshingTheCatalogFails()
    {
        using var handler = new WorkspaceHandler();
        using var http = new HttpClient(handler);
        var model = new WorkflowsPageViewModel(new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh()))
        {
            Template = "original JSON",
        };

        await model.ImportAsync(new JsonObject(), new JsonObject(), CancellationToken.None);

        Assert.Equal(1, handler.Imports);
        Assert.Equal("imported", model.Current?.Id);
        Assert.Empty(model.Template);
        Assert.Contains("Imported", model.Feedback);
        Assert.Contains("imported", model.Feedback);
        Assert.Contains("Refresh", model.Feedback);
    }

    [Fact]
    public void StepRowFallbackExcludesTheOperationAndPayload()
    {
        var step = new WorkflowStep("id", "task", "tool", "completed", "private-operation", "private-token",
            new JsonObject { ["result"] = "private-output" }, MappedInput: new JsonObject { ["input"] = "private-input" });
        var row = new WorkflowStepRow(step, "Check inventory", "Tool", "Completed");

        Assert.Equal("Check inventory, Tool, Completed", row.ToString());
    }

    private sealed class WorkspaceHandler : HttpMessageHandler
    {
        public bool HasNewExecution { get; set; }
        public bool DelayLatest { get; init; }
        public bool FailBindings { get; init; }
        public int Imports { get; private set; }
        public TaskCompletionSource Requested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var uri = request.RequestUri!;
            var path = uri.AbsolutePath;
            if (DelayLatest && path == "/api/v1/workflow-executions/latest")
            {
                Requested.SetResult();
                await Release.Task.WaitAsync(token);
            }

            if (request.Method == HttpMethod.Post && path == "/api/v1/workflows/imports") Imports++;

            object response = path switch
            {
                "/api/v1/workflow-capabilities" => Capabilities,
                "/api/v1/workflows/one" => new { workflow = Draft("one") },
                "/api/v1/workflows/two" => new { workflow = Draft("two") },
                "/api/v1/workflows/imports" => new { workflow = Draft("imported") },
                "/api/v1/workflows" => throw new HttpRequestException("Catalog unavailable"),
                "/api/v1/workflows/one/bindings" => new { bindings = new[] { new WorkflowBinding("only-one", "active", 1, new()) } },
                "/api/v1/workflows/two/bindings" when FailBindings => throw new HttpRequestException("Bindings unavailable"),
                "/api/v1/workflow-executions" => Page(uri.Query),
                "/api/v1/workflow-executions/latest" => new { execution = Run("latest", "one") },
                "/api/v1/workflow-executions/previous" => new { execution = Run("previous", "one") },
                "/api/v1/workflow-executions/second" => new { execution = Run("second", "two") },
                _ when path.EndsWith("/bindings", StringComparison.Ordinal) => new { bindings = Array.Empty<WorkflowBinding>() },
                _ when path.EndsWith("/steps", StringComparison.Ordinal) => new { steps = Array.Empty<WorkflowStep>() },
                _ when path.EndsWith("/events", StringComparison.Ordinal) => new WorkflowEventPage([], 0, 0),
                _ => throw new InvalidOperationException(path),
            };

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(response) };
        }

        private WorkflowExecutionPage Page(string query)
        {
            if (query.Contains("workflowId=two", StringComparison.Ordinal)) return new([Run("second", "two")], null);
            if (HasNewExecution && query.Contains("workflowId=one", StringComparison.Ordinal))
                return new([Run("latest", "one"), Run("previous", "one")], null);

            return new([], null);
        }

        private static Workflow Draft(string id) => new(id, "Review", 1, null, "active", WorkflowDraftEditor.NewGraph());

        private static WorkflowExecution Run(string id, string workflowId) =>
            new(id, workflowId, 1, "completed", "native", null, null, DateTimeOffset.UnixEpoch, 0);
    }

    private sealed class UncertainHistory : HttpMessageHandler
    {
        public bool WaitingForDecision { get; init; }
        public int Sequence { get; set; } = 1;
        public List<string> EventQueries { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var run = new WorkflowExecution("run", "workflow", 1, "needs_attention", "native", null, null, DateTimeOffset.UnixEpoch, Sequence);
            var current = new WorkflowStep("current", "send", "tool", "needs_attention", "operation", null, null);
            var earlier = current with { Id = "earlier", SupersededByOccurrenceId = current.Id };
            if (WaitingForDecision)
            {
                run = run with { Status = "waiting" };
                current = current with { Status = "waiting", Kind = "decision" };
                earlier = earlier with { Status = "completed", NodeId = "start", SupersededByOccurrenceId = null };
            }

            var published = new JsonObject
            {
                ["nodes"] = new JsonArray(new JsonObject { ["id"] = "send", ["label"] = "Review shipment" })
            };
            var path = request.RequestUri!.AbsolutePath;
            object result = path switch
            {
                "/api/v1/workflow-capabilities" => Capabilities,
                "/api/v1/workflows/workflow" => new { workflow = new Workflow("workflow", "Review", 1, 2, "active", WorkflowDraftEditor.NewGraph()) },
                "/api/v1/workflows/workflow/versions" => new { versions = new[] { new WorkflowVersion(2, WorkflowDraftEditor.NewGraph()), new WorkflowVersion(1, published) } },
                "/api/v1/workflows/workflow/bindings" => new { bindings = Array.Empty<WorkflowBinding>() },
                "/api/v1/workflow-executions" when request.RequestUri.Query.Contains("cursor=second") => new WorkflowExecutionPage([run with { Id = "child2" }], "third"),
                "/api/v1/workflow-executions" when request.RequestUri.Query.Contains("parentExecutionId") => new WorkflowExecutionPage([run with { Id = "child1" }], "second"),
                "/api/v1/workflow-executions" => new WorkflowExecutionPage([run], null),
                "/api/v1/workflow-executions/run" => new { execution = run },
                "/api/v1/workflow-executions/run/steps" => new { steps = new[] { earlier, current } },
                "/api/v1/workflow-executions/run/events" => ReadEvents(request.RequestUri),
                _ => throw new InvalidOperationException(path)
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(result) });
        }

        private WorkflowEventPage ReadEvents(Uri uri)
        {
            EventQueries.Add(uri.Query);
            return new([new(Sequence, "progress", DateTimeOffset.UnixEpoch, null)], Sequence, Sequence);
        }
    }

    [Fact]
    public void DeviceDiscoveryIncludesOfflineEventsAndExcludesRevokedResources()
    {
        var device = new ConnectedDevice
        {
            Trusted = true, Status = "offline", SupportedActions = ["door.lock"],
            ActionDescriptors = [new() { Action = "door.open" }, new() { Action = "door.lock" }],
            SupportedEvents = ["door.open"], EventDescriptors = [new() { Event = "door.closed" }, new() { Event = "door.open" }],
            LatestConnection = new()
            {
                SupportedEvents = ["bell.rang", "door.open"],
                EventDescriptors = [new() { Event = "door.jammed" }]
            }
        };
        Assert.Equal(["door.lock", "door.open"], WorkflowSourceCatalog.Advertised(device, false));
        Assert.Equal(["bell.rang", "door.closed", "door.jammed", "door.open"], WorkflowSourceCatalog.Advertised(device, true));
        device.Status = "revoked";
        Assert.Empty(WorkflowSourceCatalog.Advertised(device, true));
        device.Status = "offline";
        device.RevokedAt = DateTimeOffset.UtcNow;
        Assert.False(WorkflowSourceCatalog.IsTrusted(device));
    }

    [Fact]
    public void SchemaFieldsWithDotsRemainDistinctFromNestedFields()
    {
        var schema = JsonNode.Parse("""{"properties":{"release.version":{},"release":{"properties":{"version":{}}}}}""")!.AsObject();
        var paths = WorkflowMappings.FieldPaths(schema);
        Assert.Contains("release.version", paths);
        var literal = WorkflowMappings.DisplayPath(["release.version"]);
        Assert.Contains(literal, paths);
        Assert.Equal(["release.version"], WorkflowMappings.ParsePath(literal));
        Assert.Equal(["release", "version"], WorkflowMappings.ParsePath("release.version"));
    }

    [Fact]
    public void WatcherDiscoveryMatchesTheWorkflowProjectAndNativeWatcherSource()
    {
        var personal = new Watcher("w", "Review", "", "paused", [], null, "always", null, null);
        Assert.True(WorkflowSourceCatalog.IsWatcherInProject(personal, null));
        Assert.False(WorkflowSourceCatalog.IsWatcherInProject(personal, "project"));
        var project = personal with { ContextScope = new("project") };
        Assert.True(WorkflowSourceCatalog.IsWatcherInProject(project, "project"));
        Assert.False(WorkflowSourceCatalog.IsWatcherInProject(project with { Engine = "device_rule" }, "project"));
    }

    [Theory]
    [InlineData("project-a")]
    [InlineData(null)]
    public async Task ChildSelectorSkipsParentWrongProjectArchivedAndUnpublishedWorkflows(string? project)
    {
        using var handler = new ChildPages(project);
        using var http = new HttpClient(handler);
        var catalog = new WorkflowChildCatalog(new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh()), "parent", project);
        var result = await catalog.FindAsync("child", null, CancellationToken.None);

        Assert.Equal("allowed", Assert.Single(result.Workflows).Id);
        Assert.Null(result.NextCursor);
        Assert.Equal(2, handler.Requests);
    }

    [Fact]
    public async Task ChildSelectorReturnsAContinuationBeforeScanningTheEntireOwnerCatalog()
    {
        using var handler = new ChildPages("workspace", matchingPage: 5);
        using var http = new HttpClient(handler);
        var catalog = new WorkflowChildCatalog(new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh()), "parent", "workspace");

        var first = await catalog.FindAsync("child", null, CancellationToken.None);
        Assert.Empty(first.Workflows);
        Assert.NotNull(first.NextCursor);
        Assert.Equal(3, handler.Requests);

        var next = await catalog.FindAsync("child", first.NextCursor, CancellationToken.None);
        Assert.Equal("allowed", Assert.Single(next.Workflows).Id);
        Assert.Null(next.NextCursor);
        Assert.Equal(5, handler.Requests);
    }

    private sealed class ChildPages(string? project, int matchingPage = 2) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var page = request.RequestUri!.Query;
            Assert.Contains("status=active", page);
            Assert.Contains("search=child", page);
            Requests++;
            var child = new Workflow("allowed", "Child", 2, 1, "active", [], ProjectId: project);
            var cursor = System.Web.HttpUtility.ParseQueryString(page)["cursor"];
            var pageNumber = cursor is null ? 1 : int.Parse(cursor, CultureInfo.InvariantCulture);
            WorkflowPage result = pageNumber == matchingPage
                ? new([child], null)
                : new([child with { Id = "parent" }, child with { Id = "private", ProjectId = "another" },
                    child with { Id = "archive", Status = "archived" }, child with { Id = "draft", PublishedVersion = null }],
                    (pageNumber + 1).ToString(CultureInfo.InvariantCulture));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(result) });
        }
    }

    [Fact]
    public void EditingTypedLiteralsRoundTripsGraphMetadataAndAnUnrelatedStep()
    {
        using var http = new HttpClient(new PagesHandler());
        var model = new WorkflowsPageViewModel(new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh()));
        var graph = WorkflowDraftEditor.Parse("""
            {"schemaVersion":1,"entry":"test","nodes":[
              {"id":"test","kind":"condition","when":{"literal":true},"label":"Review"},
              {"id":"yes","kind":"output","value":{"literal":{"items":[1,2],"approved":true}}},
              {"id":"no","kind":"output","value":{"from":"input","path":["rejected"]}}],
             "edges":[{"id":"pass","from":"test","outcome":"true","to":"yes"},
                      {"id":"fail","from":"test","outcome":"false","to":"no"}],
             "groups":[{"id":"review","label":"Review","nodeIds":["test"],"collapsed":false}],
             "layout":{"test":{"x":30,"y":70},"yes":{"x":350,"y":40}}}
            """);
        model.Draft = WorkflowDraftEditor.Show(graph);
        var condition = model.Node("test");
        condition["when"] = WorkflowDraftEditor.LiteralExpression("boolean", "", false);
        model.UpdateNode("test", condition);
        var output = model.Node("yes");
        output["value"] = WorkflowDraftEditor.LiteralExpression("json", """{"items":[3,null],"approved":false}""", false);
        model.UpdateNode("yes", output);

        graph["nodes"]![0]!["when"] = JsonNode.Parse("""{"literal":false}""");
        graph["nodes"]![1]!["value"] = JsonNode.Parse("""{"literal":{"items":[3,null],"approved":false}}""");
        Assert.True(JsonNode.DeepEquals(graph, WorkflowDraftEditor.Parse(model.Draft)));
    }

    [Fact]
    public async Task FollowingAndChangingAServerSearchUsesTheCorrectCursor()
    {
        using var handler = new PagesHandler();
        using var http = new HttpClient(handler);
        var model = new WorkflowsPageViewModel(new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh()));
        await model.SearchAsync("release & review", CancellationToken.None);
        Assert.True(model.HasMoreWorkflows);
        await model.MoreWorkflowsAsync(CancellationToken.None);
        Assert.Equal(["one", "two"], model.Items.Select(item => item.Id));
        Assert.False(model.HasMoreWorkflows);
        await model.SearchAsync("other", CancellationToken.None);
        Assert.Equal("three", Assert.Single(model.Items).Id);
        Assert.Equal(["?status=active&search=release%20%26%20review", "?status=active&search=release%20%26%20review&cursor=opaque%2B%2F%3D", "?status=active&search=other"], handler.Queries);
    }

    [Fact]
    public async Task ChangingStatusRetainsTheQueryAndStartsFromTheFirstPage()
    {
        using var handler = new PagesHandler();
        using var http = new HttpClient(handler);
        var model = new WorkflowsPageViewModel(new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh()));
        await model.SearchAsync("release", CancellationToken.None);
        Assert.True(model.HasMoreWorkflows);
        await model.FilterAsync(WorkflowCatalogFilter.Archived, "release", CancellationToken.None);
        Assert.Equal(WorkflowCatalogFilter.Archived, model.Filter);
        await model.FilterAsync(WorkflowCatalogFilter.All, "release", CancellationToken.None);
        Assert.Equal(["?status=active&search=release", "?status=archived&search=release", "?search=release"], handler.Queries);
    }

    [Fact]
    public async Task ArchivingChecksTheConfirmedRevisionAndKeepsTheSavedDefinitionAvailableReadOnly()
    {
        using var handler = new ArchiveHandler();
        using var http = new HttpClient(handler);
        var model = new WorkflowsPageViewModel(new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh()));
        var token = CancellationToken.None;
        await model.OpenAsync("one", token);
        await model.SearchAsync("release", token);
        var selected = Assert.IsType<Workflow>(model.Current);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ArchiveAsync(selected with { Revision = 6 }, token));
        Assert.Equal(0, handler.Archives);
        model.ResourceBindings = """{"unpublished":"change"}""";
        await model.ArchiveAsync(selected, token);
        Assert.False(model.HasUnsavedChanges());

        Assert.Equal(1, handler.Archives);
        Assert.Equal(WorkflowCatalogFilter.Archived, model.Filter);
        Assert.Equal(["?status=active&search=release", "?status=archived&search=release"], handler.Queries);
        Assert.Equal(model.Current?.Id, Assert.Single(model.Items).Id);
        Assert.True(model.IsArchived);
        Assert.False(model.CanEdit);
        Assert.False(model.CanArchive);
        Assert.False(model.CanStartOrBind);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.SaveAsync(token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.PublishAsync(token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.StartAsync(token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.BindAsync(new(), new(), token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ToggleBindingAsync(new("binding", "paused", 1, new()), token));
        await model.ExportAsync(token);
        Assert.Contains("gaia.workflow.template", model.Template);
        await model.ExportDraftAsync(token);
        Assert.Equal(["?version=1", ""], handler.Exports);
        await model.OpenAsync(selected.Id, token);
        Assert.True(model.IsArchived);
        await model.FilterAsync(WorkflowCatalogFilter.Active, "release", token);
        Assert.Empty(model.Items);
        Assert.Null(model.Current);
        Assert.True(model.CanEdit);
    }

    [Fact]
    public async Task StaleServerRevisionLeavesTheDefinitionActiveAndRequiresAnotherConfirmation()
    {
        using var handler = new ArchiveHandler { RejectArchive = true };
        using var http = new HttpClient(handler);
        var model = new WorkflowsPageViewModel(new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh()));
        var token = CancellationToken.None;
        await model.OpenAsync("one", token);
        var selected = Assert.IsType<Workflow>(model.Current);
        await model.PerformAsync(ct => model.ArchiveAsync(selected, ct), token);
        Assert.Equal(1, handler.ArchiveRequests);
        Assert.Equal(0, handler.Archives);
        Assert.Same(selected, model.Current);
        Assert.True(model.CanArchive);
        Assert.False(model.IsArchived);
        Assert.Equal(WorkflowCatalogFilter.Active, model.Filter);
        Assert.NotEmpty(model.Feedback);
    }

    private sealed class ArchiveHandler : HttpMessageHandler
    {
        private Workflow workflow = new("one", "Release", 7, 1, "active", WorkflowDraftEditor.NewGraph());
        public bool RejectArchive { get; init; }
        public int ArchiveRequests { get; private set; }
        public int Archives { get; private set; }
        public List<string> Queries { get; } = [];
        public List<string> Exports { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath == "/api/v1/workflows/one" && request.Method == HttpMethod.Patch)
            {
                Assert.Equal("\"7\"", request.Headers.IfMatch.Single().Tag);
                var body = await request.Content!.ReadFromJsonAsync<JsonObject>(token);
                Assert.Equal("archived", body!["status"]?.ToString());
                Assert.Single(body);
                ArchiveRequests++;
                if (RejectArchive) return new HttpResponseMessage(HttpStatusCode.PreconditionFailed);
                workflow = workflow with { Status = "archived", Revision = 8 };
                Archives++;
                return Json(new { workflow });
            }

            Assert.Equal(HttpMethod.Get, request.Method);
            switch (uri.AbsolutePath)
            {
                case "/api/v1/workflow-capabilities":
                    return Json(Capabilities);
                case "/api/v1/workflows":
                    Queries.Add(uri.Query);
                    Workflow[] workflows = uri.Query.Contains("status=" + workflow.Status) ? [workflow] : [];
                    return Json(new { workflows });
                case "/api/v1/workflows/one":
                    return Json(new { workflow });
                case "/api/v1/workflow-executions":
                    return Json(new { executions = Array.Empty<object>() });
                case "/api/v1/workflows/one/versions":
                    return Json(new { versions = new[] { new { version = 1, definition = workflow.Draft } } });
                case "/api/v1/workflows/one/bindings":
                    return Json(new { bindings = Array.Empty<object>() });
                case "/api/v1/workflows/one/template":
                    Exports.Add(uri.Query);
                    return Json(new { template = new { format = "gaia.workflow.template" } });
                default:
                    throw new InvalidOperationException("Unexpected workflow request " + uri.AbsolutePath);
            }
        }

        private static HttpResponseMessage Json(object data) =>
            new(HttpStatusCode.OK) { Content = JsonContent.Create(data) };
    }

    private sealed class PagesHandler : HttpMessageHandler
    {
        public List<string> Queries { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Queries.Add(request.RequestUri!.Query);
            var ids = Queries.Count switch { 1 => new[] { "one" }, 2 => ["one", "two"], _ => ["three"] };
            var body = new { workflows = ids.Select(id => new { id, name=id, revision=1, status="active", draft=new { } }),
                nextCursor = Queries.Count == 1 ? "opaque+/=" : null };
            var result = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body)) };
            return Task.FromResult(result);
        }
    }

    private sealed class Endpoint : IGaiaEndpointProvider { public string ApiBaseUrl => "https://gaia.test/api/v1"; }
    private sealed class Token : IGaiaTokenProvider { public string GetAccessToken() => "test"; }
    private sealed class Refresh : IGaiaAuthRefreshHandler
    {
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
}
