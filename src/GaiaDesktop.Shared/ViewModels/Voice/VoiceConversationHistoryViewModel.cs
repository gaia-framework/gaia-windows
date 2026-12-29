using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Voice;
using GaiaDesktop.Shared.Services.Voice;
using System.Collections.ObjectModel;

namespace GaiaDesktop.Shared.ViewModels.Voice;
/// <summary>Bounded call discovery, including sessions with no transcript entries.</summary>
public sealed class VoiceConversationHistoryViewModel(IVoiceSessionDataService? data, Func<string?> conversation, Func<string, string, Task> open) : ObservableObject, IDisposable
{
    private CancellationTokenSource? request;
    private string? nextCursor;
    private VoiceSessionSummaryDto? selected;
    private string error = "";
    private bool busy;
    private AsyncRelayCommand? refresh;
    private AsyncRelayCommand? older;
    private AsyncRelayCommand? review;

    public ObservableCollection<VoiceSessionSummaryDto> Sessions { get; } = [];

    public VoiceSessionSummaryDto? Selected
    {
        get => selected;

        set
        {
            SetProperty(ref selected, value);
            review?.NotifyCanExecuteChanged();
        }
    }

    public string Error
    {
        get => error;
        private set => SetProperty(ref error, value);
    }

    public bool Busy
    {
        get => busy;

        private set
        {
            SetProperty(ref busy, value);
            CommandsChanged();
        }
    }

    public IAsyncRelayCommand RefreshCommand => refresh ??= new AsyncRelayCommand(() => LoadAsync(false), () => !Busy && data != null);

    public IAsyncRelayCommand OlderCommand => older ??= new AsyncRelayCommand(() => LoadAsync(true), () => !Busy && nextCursor != null);

    public IAsyncRelayCommand OpenCommand => review ??= new AsyncRelayCommand(OpenAsync, () => !Busy && Selected != null);

    private async Task LoadAsync(bool append)
    {
        var id = conversation();

        if (data == null || string.IsNullOrEmpty(id))
            return;

        request?.Cancel();
        request?.Dispose();
        request = new();

        var token = request.Token;
        Busy = true;
        Error = "";

        try
        {
            var page = await data.ListSessionsAsync(id, append ? nextCursor : null, token);
            token.ThrowIfCancellationRequested();

            if (id != conversation())
                return;

            if (page.Sessions.Any(item => item.ConversationId != id))
                throw new InvalidOperationException("Call ownership mismatch.");

            if (!append)
            {
                Sessions.Clear();
                Selected = null;
            }

            foreach (var item in page.Sessions)
                if (!Sessions.Any(prior => prior.SessionId == item.SessionId))
                    Sessions.Add(item);

            nextCursor = page.NextCursor;

            if (Sessions.Count == 0)
                Error = "No saved Live calls in this conversation.";
        }
        catch (OperationCanceledException)
        {
            // Leaving the conversation cancels its history request.
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested)
                Error = "Call history is temporarily unavailable.";
        }
        finally
        {
            if (!token.IsCancellationRequested)
                Busy = false;
        }
    }

    private async Task OpenAsync()
    {
        var item = Selected;

        if (item == null || item.ConversationId != conversation())
            return;

        try
        {
            await open(item.SessionId, item.ConversationId);
        }
        catch (Exception)
        {
            if (item.ConversationId == conversation())
                Error = "This saved call could not be opened.";
        }
    }

    private void CommandsChanged()
    {
        refresh?.NotifyCanExecuteChanged();
        older?.NotifyCanExecuteChanged();
        review?.NotifyCanExecuteChanged();
    }

    public void Reset()
    {
        request?.Cancel();
        request?.Dispose();
        request = null;
        Sessions.Clear();
        Selected = null;
        nextCursor = null;
        Error = "";
        Busy = false;
    }

    public void Dispose() => Reset();
}
