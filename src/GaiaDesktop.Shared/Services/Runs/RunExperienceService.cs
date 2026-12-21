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
            if (_shutdown.IsCancellationRequested || owner != _scope || owner != Current || _pending.Count >= 24)
                return;

            _pending.Add(sample);
            if (_pending.Count == 1)
                _ = FlushAsync(owner, _shutdown.Token);
        }
    }

    private async Task FlushAsync(Scope owner, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);

            RunExperienceSample[] batch;
            lock (_gate)
            {
                if (_scope != owner || Current != owner || cancellationToken.IsCancellationRequested)
                    return;

                batch = [.. _pending];
                _pending.Clear();
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            if (owner == Current)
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
            _shutdown.Cancel();
            _shutdown.Dispose();
        }
    }
}
