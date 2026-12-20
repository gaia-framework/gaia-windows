using Gaia.Sdk.Contracts.Dto.Chat;

namespace GaiaDesktop.Shared.Services.Runs;

/// <summary>Optional timing metadata: hydrate once, refresh active IDs, and cancel with the view.</summary>
public sealed class ConversationRunMetadata : IDisposable
{
    private readonly IRunService _service;
    private readonly string _conversationId;
    private readonly object _gate = new();
    private readonly Dictionary<string, RunDto> _runs = [];
    private readonly HashSet<string> _pending = [];
    private readonly Dictionary<string, int> _failures = [];
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly TimeSpan _refreshInterval;
    private CancellationTokenSource? _lifetime;
    private bool _hydrated;
    private bool _disposed;

    private static bool IsActiveRun(RunDto run) => run.Status is "queued" or "running";

    public event EventHandler? Changed;

    public Task Completion { get; private set; } = Task.CompletedTask;

    public ConversationRunMetadata(IRunService service, string conversationId, TimeSpan? refreshInterval = null)
    {
        _service = service;
        _conversationId = conversationId;
        _refreshInterval = refreshInterval ?? TimeSpan.FromSeconds(5);
    }

    public IReadOnlyList<RunDto> Snapshot
    {
        get
        {
            lock (_gate)
            {
                return _runs.Values.ToArray();
            }
        }
    }

    public void Observe(RunDto update)
    {
        lock (_gate)
        {
            if (_disposed || update.ConversationId != _conversationId || string.IsNullOrEmpty(update.Id))
            {
                return;
            }

            if (_runs.TryGetValue(update.Id, out var previous))
            {
                if (previous.Status is "completed" or "failed" or "cancelled" && IsActiveRun(update))
                {
                    return;
                }

                if (update.Status == previous.Status && update.StatusDetail == previous.StatusDetail
                    && (update.CreatedAt == null || update.CreatedAt == previous.CreatedAt)
                    && (update.CompletedAt == null || update.CompletedAt == previous.CompletedAt)
                    && (update.TriggerMessageId == null || update.TriggerMessageId == previous.TriggerMessageId)
                    && (update.ResultMessageId == null || update.ResultMessageId == previous.ResultMessageId))
                {
                    return;
                }

                update.CreatedAt ??= previous.CreatedAt;
                update.CompletedAt ??= previous.CompletedAt;
                update.ResultMessageId ??= previous.ResultMessageId;
                update.TriggerMessageId ??= previous.TriggerMessageId;
            }

            _runs[update.Id] = update;
            _pending.Add(update.Id);
            _failures.Remove(update.Id);
        }

        NotifyChanged();

        if (_wake.CurrentCount == 0)
        {
            try
            {
                _wake.Release();
            }
            catch (SemaphoreFullException)
            {
                // Concurrent observations share one pending refresh.
            }
        }
    }

    public void SetActive(bool active)
    {
        if (_disposed || active == (_lifetime != null))
        {
            return;
        }

        if (!active)
        {
            _lifetime?.Cancel();
            _lifetime = null;
            return;
        }

        lock (_gate)
        {
            _failures.Clear();
        }

        var source = new CancellationTokenSource();
        _lifetime = source;
        Completion = RunAsync(source);
    }

    private async Task RunAsync(CancellationTokenSource source)
    {
        var token = source.Token;

        try
        {
            if (!_hydrated)
            {
                for (var attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        var history = await _service.ListConversationRunsAsync(_conversationId, token);
                        token.ThrowIfCancellationRequested();

                        lock (_gate)
                        {
                            token.ThrowIfCancellationRequested();
                            foreach (var run in history.Where(run => run.ConversationId == _conversationId && !string.IsNullOrEmpty(run.Id)))
                            {
                                if (!_pending.Contains(run.Id))
                                {
                                    _runs[run.Id] = run;
                                }
                            }

                            _hydrated = true;
                        }

                        NotifyChanged();
                        break;
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch
                    {
                        // This optional API must never block or fail the chat stream.
                        if (attempt < 2)
                        {
                            await Task.Delay(_refreshInterval * (attempt + 1), token);
                        }
                    }
                }
            }

            while (!token.IsCancellationRequested)
            {
                while (await _wake.WaitAsync(0, CancellationToken.None))
                {
                    // Coalesce queued signals into this refresh. The wait for new work below observes cancellation.
                }

                string[] ids;

                lock (_gate)
                {
                    ids = _runs.Values.Where(run =>
                        (_pending.Contains(run.Id) || IsActiveRun(run)) && _failures.GetValueOrDefault(run.Id) < 3)
                        .Select(run => run.Id).ToArray();
                }

                foreach (var id in ids)
                {
                    token.ThrowIfCancellationRequested();
                    RunDto? before;

                    lock (_gate)
                    {
                        before = _runs.GetValueOrDefault(id);
                    }

                    try
                    {
                        var run = await _service.GetRunMetadataAsync(id, token);
                        token.ThrowIfCancellationRequested();

                        if (run.Id != id || run.ConversationId != _conversationId)
                        {
                            throw new InvalidDataException("Run metadata identity mismatch.");
                        }

                        if (before != null && !IsActiveRun(before) && IsActiveRun(run))
                        {
                            throw new InvalidDataException("Run metadata has not observed the terminal event yet.");
                        }

                        lock (_gate)
                        {
                            // A status event arriving during the request wins; the next read resolves its timing.
                            if (ReferenceEquals(before, _runs.GetValueOrDefault(id)))
                            {
                                run.TriggerMessageId ??= before?.TriggerMessageId;
                                _runs[id] = run;
                                _pending.Remove(id);
                            }

                            _failures.Remove(id);
                        }
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch
                    {
                        lock (_gate)
                        {
                            _failures[id] = _failures.GetValueOrDefault(id) + 1;
                        }
                    }
                }

                if (ids.Length > 0)
                {
                    NotifyChanged();
                }

                bool hasActive;

                lock (_gate)
                {
                    hasActive = _runs.Values.Any(run =>
                        (_pending.Contains(run.Id) || IsActiveRun(run)) && _failures.GetValueOrDefault(run.Id) < 3);
                }

                await _wake.WaitAsync(hasActive ? _refreshInterval : Timeout.InfiniteTimeSpan, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // View hiding, navigation and disposal cancel optional reads and waits.
        }
        finally
        {
            source.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        SetActive(false);
        _disposed = true;
        Changed = null;
    }

    private void NotifyChanged()
    {
        foreach (EventHandler handler in Changed?.GetInvocationList() ?? [])
        {
            try
            {
                handler(this, EventArgs.Empty);
            }
            catch
            {
                // A supplementary presentation subscriber cannot stop metadata recovery.
            }
        }
    }
}
