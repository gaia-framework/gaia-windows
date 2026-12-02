using Gaia.Sdk.Contracts.Models.Tasks;
using GaiaDesktop.Shared.Models.Tasks;
using Gaia.Sdk.Contracts.Services.Tasks;
using GaiaDesktop.Shared.ViewModels.Pages;
using System.Text.Json.Nodes;

namespace GaiaDesktop.Tests.Tasks;

public sealed class TasksPageViewModelTests
{
    [Theory]
    [InlineData("paused")]
    [InlineData("history")]
    [InlineData("all")]
    public async Task CreationReturnsToUpcomingAndNotifiesTheSelectedFilter(string previousFilter)
    {
        var created = ScheduledTaskDraftTests.Fixture() with { Status = "active" };
        var service = new FakeTasksService
        {
            List = _ => Task.FromResult<IReadOnlyList<ScheduledTask>>([created]),
        };
        using var viewModel = new TasksPageViewModel(service) { Filter = previousFilter };
        var filterNotifications = new List<string>();
        viewModel.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(viewModel.Filter)) filterNotifications.Add(viewModel.Filter);
        };

        await viewModel.SaveAsync(new ScheduledTaskDraft { Text = "New reminder", Timezone = "UTC" }, null);

        Assert.Equal("upcoming", viewModel.Filter);
        Assert.Equal(["upcoming"], filterNotifications);
        Assert.Equal(created.Id, Assert.Single(viewModel.Items).Id);
    }

    [Fact]
    public async Task ObsoleteReadsAndDisposalCannotRestoreRows()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<ScheduledTask>>();
        var service = new FakeTasksService { List = _ => pending.Task };
        using var viewModel = new TasksPageViewModel(service);
        var oldRead = viewModel.RefreshAsync();
        service.List = _ => Task.FromResult<IReadOnlyList<ScheduledTask>>([]);

        await viewModel.RefreshAsync();
        pending.SetResult([ScheduledTaskDraftTests.Fixture() with { Status = "active" }]);
        await oldRead;

        Assert.Empty(viewModel.Items);
        pending = new TaskCompletionSource<IReadOnlyList<ScheduledTask>>();
        service.List = _ => pending.Task;
        var unloadingRead = viewModel.RefreshAsync();
        viewModel.Dispose();
        pending.SetResult([ScheduledTaskDraftTests.Fixture() with { Status = "active" }]);
        await unloadingRead;
        Assert.Empty(viewModel.Items);
    }

    [Fact]
    public async Task LateFailureAfterDisposalIsIgnored()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<ScheduledTask>>();
        var service = new FakeTasksService { List = _ => pending.Task };
        using var viewModel = new TasksPageViewModel(service);
        var read = viewModel.RefreshAsync();

        viewModel.Dispose();
        pending.SetException(new HttpRequestException("Obsolete request"));
        await read;

        Assert.Empty(viewModel.Error);
        Assert.Empty(viewModel.Items);
    }

    [Fact]
    public async Task SaveReadsLatestAndRejectsConflictsWithoutWriting()
    {
        var original = ScheduledTaskDraftTests.Fixture();
        var service = new FakeTasksService { Task = original with { Status = "completed" } };
        using var viewModel = new TasksPageViewModel(service);
        var draft = ScheduledTaskDraft.FromTask(original);
        draft.Text = "Edit";

        await Assert.ThrowsAsync<InvalidOperationException>(() => viewModel.SaveAsync(draft, original));

        Assert.Equal(0, service.Writes);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task DuplicateCreateDoesNotSubmitTwice()
    {
        var pending = new TaskCompletionSource<ScheduledTask>();
        var service = new FakeTasksService { Create = _ => pending.Task };
        using var viewModel = new TasksPageViewModel(service);
        var draft = new ScheduledTaskDraft { Text = "Remember", Timezone = "UTC" };
        var first = viewModel.SaveAsync(draft, null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => viewModel.SaveAsync(draft, null));
        pending.SetResult(ScheduledTaskDraftTests.Fixture());
        await first;

        Assert.Equal(1, service.Writes);
    }

    [Fact]
    public async Task CancellationAfterReadPreventsUpdate()
    {
        using var cancellation = new CancellationTokenSource();
        var service = new FakeTasksService { Read = () => cancellation.Cancel() };
        using var viewModel = new TasksPageViewModel(service);
        var task = ScheduledTaskDraftTests.Fixture();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => viewModel.SaveAsync(ScheduledTaskDraft.FromTask(task), task, cancellation.Token));

        Assert.Equal(0, service.Writes);
    }

    [Fact]
    public async Task FilterAndSearchRetainOnlyMatchingOwnedRows()
    {
        var service = new FakeTasksService
        {
            List = _ => Task.FromResult<IReadOnlyList<ScheduledTask>>([
                ScheduledTaskDraftTests.Fixture(),
                ScheduledTaskDraftTests.Fixture() with { Id = "done", Status = "completed" },
            ]),
        };
        using var viewModel = new TasksPageViewModel(service);

        await viewModel.RefreshAsync();
        Assert.Empty(viewModel.Items);
        viewModel.Filter = "paused";
        Assert.Single(viewModel.Items);
        viewModel.Filter = "history";
        Assert.Equal("done", Assert.Single(viewModel.Items).Id);
        viewModel.Search = "missing";
        Assert.Empty(viewModel.Items);
    }

    private sealed class FakeTasksService : IScheduledTasksService
    {
        public ScheduledTask Task { get; init; } = ScheduledTaskDraftTests.Fixture();
        public Func<CancellationToken, Task<IReadOnlyList<ScheduledTask>>> List { get; set; } = _ => System.Threading.Tasks.Task.FromResult<IReadOnlyList<ScheduledTask>>([]);
        public Func<JsonObject, Task<ScheduledTask>>? Create { get; init; }
        public Action? Read { get; init; }
        public int Writes { get; private set; }

        public Task<IReadOnlyList<ScheduledTask>> ListAsync(CancellationToken cancellationToken = default) => List(cancellationToken);

        public Task<ScheduledTask> GetAsync(string id, CancellationToken cancellationToken = default)
        {
            Read?.Invoke();
            return System.Threading.Tasks.Task.FromResult(Task);
        }

        public Task<ScheduledTask> CreateAsync(JsonObject request, CancellationToken cancellationToken = default)
        {
            Writes++;
            return Create?.Invoke(request) ?? System.Threading.Tasks.Task.FromResult(Task);
        }

        public Task<ScheduledTask> UpdateAsync(string id, JsonObject request, CancellationToken cancellationToken = default)
        {
            Writes++;
            return System.Threading.Tasks.Task.FromResult(Task);
        }

        public Task PauseAsync(string id, CancellationToken cancellationToken = default) => System.Threading.Tasks.Task.CompletedTask;
        public Task ResumeAsync(string id, CancellationToken cancellationToken = default) => System.Threading.Tasks.Task.CompletedTask;
        public Task CancelAsync(string id, CancellationToken cancellationToken = default) => System.Threading.Tasks.Task.CompletedTask;
        public Task DeleteAsync(string id, CancellationToken cancellationToken = default) => System.Threading.Tasks.Task.CompletedTask;
        public Task<IReadOnlyList<ScheduledTaskExecution>> ListExecutionsAsync(string id, CancellationToken cancellationToken = default)
            => System.Threading.Tasks.Task.FromResult<IReadOnlyList<ScheduledTaskExecution>>([]);
    }
}
