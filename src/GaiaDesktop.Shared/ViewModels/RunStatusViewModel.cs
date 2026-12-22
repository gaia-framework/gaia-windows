using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Contracts.Dto.Chat;

namespace GaiaDesktop.Shared.ViewModels;

/// <summary>Presentation of persisted Run timing. Message/provider timing is deliberately excluded.</summary>
public sealed class RunStatusViewModel : ObservableObject
{
    private RunDto _run;
    private string _text = "";
    private bool _pendingApproval;
    private bool _reconnecting;
    private bool _showInspection;

    public RunStatusViewModel(RunDto run)
    {
        _run = run;
        Update(run, DateTimeOffset.UtcNow);
    }

    public string RunId => _run.Id;
    public string ConversationId => _run.ConversationId;
    public bool WaitingForApproval => _pendingApproval || _run.StatusDetail == "waiting_for_approval";
    public string? PauseTitle => IsActive ? _run.StatusDetail switch
    {
        "waiting_for_budget" => "Run paused for budget",
        "waiting_for_recovery" => "Run paused for recovery",
        _ => null
    } : null;
    public string? TriggerMessageId => _run.TriggerMessageId;

    public string Text
    {
        get => _text;
        private set => SetProperty(ref _text, value);
    }

    public bool ShowInspection
    {
        get => _showInspection;
        internal set => SetProperty(ref _showInspection, value);
    }

    public bool IsActive => IsActiveRun(_run);

    public bool IsCompleted => _run.Status == "completed";

    public bool IsFailed => _run.Status == "failed";

    public bool IsCancelled => _run.Status == "cancelled";

    public bool NeedsTick => IsActive && Parse(_run.CreatedAt).HasValue;

    public void Update(RunDto run, DateTimeOffset now, bool pendingApproval = false, bool reconnecting = false)
    {
        _run = run;
        _pendingApproval = pendingApproval;
        _reconnecting = reconnecting;
        var label = Label(run, pendingApproval, reconnecting);
        Text = Duration(run, now) is { } duration ? $"{label} · {duration}" : label;
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(IsCompleted));
        OnPropertyChanged(nameof(IsFailed));
        OnPropertyChanged(nameof(IsCancelled));
        OnPropertyChanged(nameof(NeedsTick));
    }

    public void Tick(DateTimeOffset now) => Update(_run, now, _pendingApproval, _reconnecting);

    public static bool IsActiveRun(RunDto run) => run.Status is "queued" or "running";

    public static string Label(RunDto run, bool pendingApproval = false, bool reconnecting = false) => run.Status switch
    {
        "completed" => "Completed",
        "failed" => "Failed",
        "cancelled" => "Cancelled",
        _ => run.StatusDetail switch
        {
            "cancelling" => "Cancelling",
            _ when pendingApproval => "Waiting for approval",
            "waiting_for_approval" => "Waiting for approval",
            "waiting_for_workspace" => "Preparing workspace",
            "waiting_for_budget" => "Paused for budget",
            "waiting_for_recovery" => "Waiting to resume",
            "waiting_for_voice_context" => "Waiting for your response",
            _ when reconnecting => "Reconnecting",
            _ => run.Status == "queued" ? "Queued" : "Running",
        },
    };

    public static string? Duration(RunDto run, DateTimeOffset now)
    {
        var start = Parse(run.CreatedAt);
        var active = IsActiveRun(run);
        var end = active ? now : Parse(run.CompletedAt);

        if (!start.HasValue || !end.HasValue || end < start)
        {
            return run.Status is "completed" or "cancelled" or "failed" ? "Duration unavailable" : null;
        }

        var seconds = (long)Math.Floor((end.Value - start.Value).TotalSeconds);

        return seconds switch
        {
            0 when active => null,
            < 60 => $"{seconds}s",
            < 3600 => $"{seconds / 60}m {seconds % 60:00}s",
            _ => $"{seconds / 3600}h {seconds / 60 % 60:00}m",
        };
    }

    private static DateTimeOffset? Parse(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) ? parsed : null;
}
