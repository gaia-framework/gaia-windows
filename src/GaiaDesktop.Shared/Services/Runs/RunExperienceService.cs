using Gaia.Sdk.Core;
using Gaia.Sdk.Runs;

namespace GaiaDesktop.Shared.Services.Runs;

/// <summary>One capability request per signed-in endpoint; no per-token traffic.</summary>
public sealed class RunExperienceService(IRunsClient runs, IGaiaEndpointProvider endpoint, IGaiaTokenProvider tokens) : IDisposable
{
    private readonly Lock _gate = new();
    private readonly IGaiaAuthorizationNotifications? _authorization = tokens as IGaiaAuthorizationNotifications;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly List<RunExperienceSample> _pending = [];
    private readonly Dictionary<(string Stage, string Outcome), int> _coverage = [];
    private bool _flushScheduled;
    private Task<RunExperienceConfig>? _config;
    private Scope? _scope;

    internal readonly record struct Scope(string Endpoint, long? Generation);

    internal Scope Current => new(endpoint.ApiBaseUrl, _authorization?.AuthorizationGeneration);

    internal Task<RunExperienceConfig> GetConfigAsync(Scope owner)
    {
        lock (_gate)
        {
            if (owner != Current || _shutdown.IsCancellationRequested)
                return Task.FromResult(new RunExperienceConfig());

            if (_scope != owner)
            {
                _scope = owner;
                _pending.Clear();
                _coverage.Clear();
                _flushScheduled = false;
                _config = null;
            }

            return _config ??= DiscoverAsync(owner, _shutdown.Token);
        }
    }

    private async Task<RunExperienceConfig> DiscoverAsync(Scope owner, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            var config = await runs.GetRunExperienceConfigAsync(timeout.Token).ConfigureAwait(false);

            return Current == owner ? config : new();
        }
        catch (Exception)
        {
            // A server without this optional endpoint still supports ordinary chat.
            return new();
        }
    }

    internal void Record(Scope owner, RunExperienceSample sample)
    {
        lock (_gate)
        {
            if (!CanSample(owner))
                return;

            if (_pending.Count >= 24)
            {
                AddCoverage(owner, sample.Stage, "dropped");
                return;
            }

            _pending.Add(sample);
            ScheduleFlush(owner);
        }
    }

    private bool CanSample(Scope owner) => !_shutdown.IsCancellationRequested && owner == _scope && owner == Current &&
        _config is { IsCompletedSuccessfully: true } && _config.Result.SampleRate is > 0 and <= 1;

    internal void Started(Scope owner, string stage) => Count(owner, stage, "started");

    internal void Discarded(Scope owner, string stage) => Count(owner, stage, "discarded");

    private void Count(Scope owner, string stage, string outcome)
    {
        lock (_gate)
        {
            if (CanSample(owner))
                AddCoverage(owner, stage, outcome);
        }
    }

    private void AddCoverage(Scope owner, string stage, string outcome)
    {
        if (_config?.Result.CoverageEnabled != true)
            return;

        var key = (stage, outcome);
        if (!_coverage.TryGetValue(key, out var count) && _coverage.Count >= 21)
            return;

        _coverage[key] = Math.Min(count + 1, 1_000_000);
        ScheduleFlush(owner);
    }

    private void ScheduleFlush(Scope owner)
    {
        if (_flushScheduled)
            return;

        _flushScheduled = true;
        _ = FlushAsync(owner, _shutdown.Token);
    }

    private async Task FlushAsync(Scope owner, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);

            RunExperienceSample[] batch;
            RunExperienceCoverage[]? coverage;
            lock (_gate)
            {
                if (_scope != owner || Current != owner || cancellationToken.IsCancellationRequested)
                    return;

                batch = [.. _pending];
                coverage = _config?.Result.CoverageEnabled == true
                    ? [.. _coverage.Select(entry => new RunExperienceCoverage(entry.Key.Stage, entry.Key.Outcome, entry.Value))]
                    : null;
                _pending.Clear();
                _coverage.Clear();
                _flushScheduled = false;
            }

            if (owner != Current)
                return;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            if (coverage != null)
                await runs.ReportRunExperienceBatchAsync("windows", batch, coverage, timeout.Token).ConfigureAwait(false);
            else
                await runs.ReportRunExperienceAsync("windows", batch, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Best effort only. No diagnostics payload is retained or retried.
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_shutdown.IsCancellationRequested)
                return;

            _pending.Clear();
            _coverage.Clear();
            _shutdown.Cancel();
            _shutdown.Dispose();
        }
    }
}
