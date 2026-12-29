using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Runs;
using GaiaDesktop.Shared.Services.Runs;

namespace GaiaDesktop.Shared.ViewModels;

/// <summary>Transient, page-owned state. Never retain snapshots across conversations or accounts.</summary>
public sealed partial class RunInspectorViewModel(IRunsClient runs, RunExperienceService experience) : ObservableObject, IDisposable
{
    private readonly RunExperienceService.Scope _owner = experience.Current;
    private readonly Stack<string> _history = new();
    private CancellationTokenSource? _operation;
    private string? _runId;

    [ObservableProperty]
    public partial bool Available { get; private set; }

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPageOlder))]
    [NotifyPropertyChangedFor(nameof(CanPageNewer))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleEvents))]
    public partial RunInspectionView? Snapshot { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    [ObservableProperty]
    public partial bool CanGoBack { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleEvents))]
    public partial bool ExpandedHistory { get; set; }

    public IReadOnlyList<InspectionRow>? VisibleEvents => ExpandedHistory ? Snapshot?.Events : Snapshot?.Preview;

    [ObservableProperty]
    public partial string? Rating { get; private set; }

    [ObservableProperty]
    public partial int ReasonIndex { get; set; }

    public bool Positive => Rating == "positive";

    public bool Negative => Rating == "negative";

    public bool ShowReasons => Negative;

    public bool HasRating => Rating is "positive" or "negative";

    internal RunRenderTimings Timings { get; } = new(experience);

    public bool OwnerCurrent => !_disabled && _owner == experience.Current;

    public bool Valid => Available && OwnerCurrent;

    public async Task InitializeAsync()
    {
        var config = await experience.GetConfigAsync(_owner);
        if (_owner != experience.Current || _disabled)
            return;

        Available = config.InspectionEnabled;
        ConversationAvailable = Available && config.ConversationInspectionEnabled;
        Timings.Enable(config.SampleRate);
    }

    private bool _disabled;

    public void Dispose()
    {
        _disabled = true;
        Available = false;
        ConversationAvailable = false;
        Timings.Enable(0);
        Close();
    }

    [RelayCommand]
    public void Close()
    {
        CancelPending();
        ClearConversation();
        _history.Clear();
        _runId = null;
        CanGoBack = false;
        Snapshot = null;
        Error = null;
        Notice = null;
        IsOpen = false;
        Rating = null;
        ReasonIndex = 0;
    }

    public Task OpenAsync(string id)
    {
        if (!Valid || string.IsNullOrWhiteSpace(id))
            return Task.CompletedTask;

        ClearConversation();
        _history.Clear();
        return NavigateAsync(id);
    }

    public Task InspectChildAsync(string id)
    {
        if (!Valid || IsBusy || _runId == null || id == _runId || string.IsNullOrWhiteSpace(id))
            return Task.CompletedTask;

        if (_history.Contains(id))
        {
            while (_history.Pop() != id)
            {
                // Discard intervening entries so Back returns to the parent run.
            }
        }
        else
        {
            _history.Push(_runId);
        }

        return NavigateAsync(id);
    }

    [RelayCommand]
    private Task BackAsync()
    {
        if (!Valid || !IsOpen || IsBusy)
            return Task.CompletedTask;

        if (_history.TryPop(out var id))
            return NavigateAsync(id);

        if (Conversation != null)
            ShowConversation();

        return Task.CompletedTask;
    }

    private Task NavigateAsync(string id)
    {
        _runId = id;
        IsConversation = false;
        CanGoBack = _history.Count > 0 || Conversation != null;
        ExpandedHistory = false;
        Snapshot = null;
        IsOpen = true;
        return RefreshAsync();
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (IsConversation)
        {
            await LoadConversationAsync(_before, PageChange.Refresh);
            return;
        }

        if (!Valid || _runId == null)
            return;

        var id = _runId;
        using var pending = BeginRequest();

        try
        {
            var run = await runs.GetRunInspectionAsync(id, pending.Token);
            if (!IsCurrent(pending))
                return;

            if (run.RunId != id || run.Usage is null || run.Context is null || run.Timeline is null || run.Gaps is null)
                throw new InvalidDataException("Incomplete Run inspection.");

            Snapshot = new(run);
            Rating = run.Feedback?.Rating;
            ReasonIndex = Math.Max(0, Array.IndexOf(Reasons, run.Feedback?.Reason));
        }
        catch (Exception)
        {
            if (IsCurrent(pending))
                Error = Snapshot is null
                    ? "Run details are unavailable. Check your connection or refresh to try again."
                    : "Refresh failed. Showing the previous snapshot.";
        }
        finally
        {
            EndRequest(pending);
        }
    }

    private static readonly string?[] Reasons = [null, "incorrect", "wrong_tool", "incomplete", "slow", "instructions", "other"];

    [RelayCommand]
    public void ChooseRating(string value)
    {
        if (value == Rating || value is not ("positive" or "negative"))
            return;

        Rating = value;
        Notice = null;
        ReasonIndex = 0;
    }

    partial void OnRatingChanged(string? value)
    {
        OnPropertyChanged(nameof(Positive));
        OnPropertyChanged(nameof(Negative));
        OnPropertyChanged(nameof(ShowReasons));
        OnPropertyChanged(nameof(HasRating));
    }

    partial void OnReasonIndexChanged(int value) => Notice = null;

    [RelayCommand]
    public async Task SaveFeedbackAsync()
    {
        if (!Valid || IsBusy || Snapshot is not { CanRate: true } snapshot || !HasRating)
            return;

        var feedback = new RunFeedback(Rating!, ShowReasons ? Reasons.ElementAtOrDefault(ReasonIndex) : null);
        using var pending = BeginRequest();

        try
        {
            await runs.SubmitRunFeedbackAsync(snapshot.Source.RunId, feedback, pending.Token);
            if (IsCurrent(pending))
                Notice = "Feedback saved.";
        }
        catch (Exception)
        {
            if (IsCurrent(pending))
                Error = "We couldn’t confirm your feedback. Refresh to check your rating.";
        }
        finally
        {
            EndRequest(pending);
        }
    }

    public async Task<RunEvaluationSample?> ExportAsync()
    {
        if (!Valid || IsBusy || Snapshot == null)
            return null;

        using var pending = BeginRequest();
        try
        {
            var sample = await runs.GetRunEvaluationSampleAsync(Snapshot.Source.RunId, pending.Token);
            if (sample.Version != 1)
                throw new InvalidDataException("Unsupported sample format.");

            return IsCurrent(pending) ? sample : null;
        }
        catch (Exception)
        {
            if (IsCurrent(pending))
                Error = "The evaluation sample is unavailable.";

            return null;
        }
        finally
        {
            EndRequest(pending);
        }
    }

    public void Announce(string message)
    {
        if (Valid && IsOpen)
            Notice = message;
    }

    private CancellationTokenSource BeginRequest()
    {
        CancelPending();
        IsBusy = true;
        Notice = null;
        Error = null;
        _operation = new CancellationTokenSource();
        return _operation;
    }

    private void CancelPending()
    {
        var previous = _operation;
        _operation = null;
        previous?.Cancel();
        IsBusy = false;
    }

    private bool IsCurrent(CancellationTokenSource pending)
        => ReferenceEquals(pending, _operation) && Valid && IsOpen;

    private void EndRequest(CancellationTokenSource pending)
    {
        if (ReferenceEquals(pending, _operation))
        {
            _operation = null;
            IsBusy = false;
        }
    }
}
