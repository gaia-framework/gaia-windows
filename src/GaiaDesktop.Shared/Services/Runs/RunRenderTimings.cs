using System.Diagnostics;
using Gaia.Sdk.Contracts.Dto.Chat;

namespace GaiaDesktop.Shared.Services.Runs;

/// <summary>UI-thread measurements for a single outgoing turn. IDs never enter the sample batch.</summary>
public sealed class RunRenderTimings(RunExperienceService experience)
{
    private readonly RunExperienceService.Scope _owner = experience.Current;
    private readonly HashSet<string> _active = new(StringComparer.Ordinal);
    private double _sampleRate;
    private long? _sent;
    private long? _receivedApproval;
    private (string RequestId, long Start)? _decision;
    private long? _reconnecting;
    private string? _approvalId;
    private WeakReference<object>? _terminal;

    public bool Sampling => _sampleRate > 0;

    public string? RunId { get; private set; }

    public bool AwaitingRender => _sent != null && RunId != null && (_active.Contains("first_activity") ||
        _active.Contains("first_text") || _receivedApproval != null || _terminal != null);

    internal void Enable(double sampleRate)
    {
        Reset();
        _sampleRate = sampleRate is > 0 and <= 1 ? sampleRate : 0;
    }

    public void Reset()
    {
        foreach (var stage in _active)
            experience.Discarded(_owner, stage);

        _active.Clear();
        RunId = null;
        _sent = null;
        _receivedApproval = null;
        _approvalId = null;
        _decision = null;
        _reconnecting = null;
        _terminal = null;
    }

    internal void Send()
    {
        Reset();
        if (_sampleRate <= 0 || Random.Shared.NextDouble() >= _sampleRate || experience.Current != _owner)
            return;

        _sent = Stopwatch.GetTimestamp();
        Start("first_activity");
        Start("first_text");
        Start("final_render");
    }

    internal void DiscardUnboundSend()
    {
        // Validation or upload can end the send before any run starts. Ignore unrelated later metadata.
        if (_sent != null && RunId == null)
            Reset();
    }

    internal void Observe(RunMetadataUpdate update)
    {
        var run = update.Run;
        var reconnecting = update.IsReconnecting;
        if (_sent == null || !string.IsNullOrEmpty(run.ParentRunId))
            return;

        if (RunId == null && reconnecting == false && !string.IsNullOrWhiteSpace(run.Id))
            RunId = run.Id;

        if (run.Id != RunId)
            return;

        ObserveConnection(update);

        if (run.Status is "failed" or "cancelled")
            Reset();
        else if (_decision != null)
            ObserveDecision(update);
    }

    private void ObserveConnection(RunMetadataUpdate update)
    {
        var settled = update.IsRecoverySnapshot && (update.PendingApprovalId != null ||
            update.Run.Status is "completed" or "failed" or "cancelled" ||
            RunPauseDto.IsPaused(update.Run.Status, update.Run.StatusDetail));

        if (update.IsReconnecting == true && !settled && _reconnecting == null)
        {
            Start("caught_up");
            _reconnecting = Stopwatch.GetTimestamp();
        }
        else if ((update.IsReconnecting == false || settled) && _reconnecting != null)
        {
            Measure("caught_up", _reconnecting);
            _reconnecting = null;
        }
    }

    private void ObserveDecision(RunMetadataUpdate update)
    {
        // Connection-only markers also say "running". Only the server's state proves progress.
        if (update.IsReconnecting != null && !update.IsRecoverySnapshot)
            return;

        var run = update.Run;
        if (update.PendingApprovalId is { } pending)
            ResumeDecision(pending);
        else if (run.Status == "completed" ||
            (run is { Status: "running", StatusDetail: not ("waiting_for_approval" or "cancelling") } &&
                !RunPauseDto.IsPaused(run.Status, run.StatusDetail)))
            ResumeDecision();
    }

    internal void Approval(string id, string requestId)
    {
        if (id != RunId || _approvalId == requestId)
            return;

        ResumeDecision(requestId);
        Start("approval_visible");
        _receivedApproval = Stopwatch.GetTimestamp();
        _approvalId = requestId;
    }

    internal void Decision(string id, string requestId)
    {
        if (id != RunId)
            return;

        Start("approval_resume");
        _decision = (requestId, Stopwatch.GetTimestamp());
    }

    internal void DiscardDecision(string id, string requestId)
    {
        if (id == RunId && _decision?.RequestId == requestId)
        {
            Discard("approval_resume");
            _decision = null;
        }
    }

    private void ResumeDecision(string? pendingId = null)
    {
        if (_decision is not { } decision || pendingId == decision.RequestId)
            return;

        _decision = null;
        Measure("approval_resume", decision.Start);
    }

    internal void Complete(string? id, object row)
    {
        if (id != null && RunId == id)
            _terminal = new(row);
    }

    public void Rendered(string id, bool text, bool final, string? approvalId, object? row = null)
    {
        if (_sent == null || RunId != id)
            return;

        Measure("first_activity", _sent);

        if (text)
            Measure("first_text", _sent);

        if (_receivedApproval != null && _approvalId != null && approvalId == _approvalId)
        {
            Measure("approval_visible", _receivedApproval);
            _receivedApproval = null;
        }

        if (final && _terminal != null && _terminal.TryGetTarget(out var terminal) && ReferenceEquals(row, terminal))
        {
            Measure("final_render", _sent);
            Reset();
        }
    }

    private void Start(string stage)
    {
        if (!_active.Add(stage))
            experience.Discarded(_owner, stage);

        experience.Started(_owner, stage);
    }

    private void Discard(string stage)
    {
        if (_active.Remove(stage))
            experience.Discarded(_owner, stage);
    }

    private void Measure(string stage, long? start)
    {
        if (start == null || !_active.Remove(stage))
            return;

        var ms = Stopwatch.GetElapsedTime(start.Value).TotalMilliseconds;
        if (ms is >= 0 and <= 3_600_000)
            experience.Record(_owner, new(stage, (int)Math.Round(ms)));
        else
            experience.Discarded(_owner, stage);
    }
}
