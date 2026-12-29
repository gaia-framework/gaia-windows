using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Models.Memories;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Memories;
using GaiaDesktop.Shared.Services.Conversations;

namespace GaiaDesktop.Shared.ViewModels.Settings;

public sealed class MemorySettingsViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject, IDisposable
{
    private const int PageSize = 50;
    private readonly IMemoryService _memoryService;
    private readonly IConversationService _conversationService;
    private readonly ILoggerService _loggerService;
    private CancellationTokenSource? _searchCancellation;
    private int _requestVersion;
    private int _summaryRequestVersion;
    private string _searchText = string.Empty;
    private string? _nextCursor;
    private string _errorMessage = string.Empty;
    private bool _isBusy;
    private bool _isLoadingMore;
    private bool _isSummaryBusy;
    private string _summaryErrorMessage = string.Empty;
    private int _total;
    private int _allTotal;
    private bool _recallEnabled;
    private bool _recallAvailable;
    private bool _isRecallBusy;
    private string _recallErrorMessage = string.Empty;
    private bool _disposed;

    public MemorySettingsViewModel(IMemoryService memoryService, IConversationService conversationService, ILoggerService loggerService)
    {
        _memoryService = memoryService;
        _conversationService = conversationService;
        _loggerService = loggerService;
        RefreshCommand = new AsyncRelayCommand(
            RefreshAsync,
            () => !IsBusy && !IsLoadingMore);
        LoadMoreCommand = new AsyncRelayCommand(
            () => LoadAsync(true),
            () => HasMore && !IsBusy && !IsLoadingMore);
    }

    public ObservableCollection<MemoryItem> Memories { get; } = new();
    public ICommand RefreshCommand { get; }
    public ICommand LoadMoreCommand { get; }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                OnPropertyChanged(nameof(EmptyMessage));
                _ = ScheduleSearchAsync();
            }
        }
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (!SetProperty(ref _errorMessage, value)) return;
            OnPropertyChanged(nameof(HasError));
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(CountLabel));
        }
    }
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsEmpty));
                OnPropertyChanged(nameof(CountLabel));
                (LoadMoreCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
                (RefreshCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
            }
        }
    }
    public bool IsLoadingMore
    {
        get => _isLoadingMore;
        private set
        {
            if (SetProperty(ref _isLoadingMore, value))
            {
                (LoadMoreCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
                (RefreshCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
            }
        }
    }
    public bool IsSummaryBusy
    {
        get => _isSummaryBusy;
        private set
        {
            if (SetProperty(ref _isSummaryBusy, value)) OnPropertyChanged(nameof(SummaryLabel));
        }
    }
    public string SummaryErrorMessage
    {
        get => _summaryErrorMessage;
        private set
        {
            if (SetProperty(ref _summaryErrorMessage, value))
            {
                OnPropertyChanged(nameof(HasSummaryError));
                OnPropertyChanged(nameof(SummaryLabel));
            }
        }
    }
    public bool HasSummaryError => !string.IsNullOrWhiteSpace(SummaryErrorMessage);
    public int Total { get => _total; private set { SetProperty(ref _total, value); OnPropertyChanged(nameof(CountLabel)); OnPropertyChanged(nameof(IsEmpty)); OnPropertyChanged(nameof(HasMemories)); } }
    public int AllTotal { get => _allTotal; private set { SetProperty(ref _allTotal, value); OnPropertyChanged(nameof(HasMemories)); OnPropertyChanged(nameof(SummaryLabel)); } }
    public string SummaryLabel
    {
        get
        {
            if (IsSummaryBusy)
                return "Loading memory count...";

            if (HasSummaryError)
                return "Memory count unavailable";

            if (AllTotal == 0)
                return "No saved memories";

            return $"{AllTotal} saved {(AllTotal == 1 ? "memory" : "memories")}";
        }
    }
    public string CountLabel
    {
        get
        {
            if (IsBusy || HasError) return string.Empty;
            return string.IsNullOrWhiteSpace(SearchText) ? $"{Total} saved" : $"{Total} matching";
        }
    }

    public bool IsEmpty => !IsBusy && !HasError && Memories.Count == 0;
    public string EmptyMessage => string.IsNullOrWhiteSpace(SearchText)
        ? "No saved memories yet."
        : "No saved memories match your search.";
    public bool HasMemories => AllTotal > 0;
    public bool HasMore => !string.IsNullOrWhiteSpace(_nextCursor);
    public bool RecallEnabled { get => _recallEnabled; private set => SetProperty(ref _recallEnabled, value); }
    public bool RecallAvailable { get => _recallAvailable; private set { if (SetProperty(ref _recallAvailable, value)) OnPropertyChanged(nameof(CanUpdateRecall)); } }
    public bool IsRecallBusy { get => _isRecallBusy; private set { if (SetProperty(ref _isRecallBusy, value)) OnPropertyChanged(nameof(CanUpdateRecall)); } }
    public bool CanUpdateRecall => RecallAvailable && !IsRecallBusy;
    public string RecallErrorMessage { get => _recallErrorMessage; private set { if (SetProperty(ref _recallErrorMessage, value)) OnPropertyChanged(nameof(HasRecallError)); } }
    public bool HasRecallError => !string.IsNullOrWhiteSpace(RecallErrorMessage);

    public Task InitializeAsync() => Task.WhenAll(LoadSummaryAsync(), LoadRecallPreferenceAsync());

    public async Task LoadRecallPreferenceAsync()
    {
        try
        {
            IsRecallBusy = true;
            RecallErrorMessage = string.Empty;
            var preference = await _conversationService.GetRecallPreferenceAsync();
            RecallEnabled = preference.Enabled;
            RecallAvailable = preference.Available;
        }
        catch (Exception exception)
        {
            _loggerService.Error(exception, "Failed to load conversation recall preference");
            RecallAvailable = false;
            RecallErrorMessage = "Conversation history preference is unavailable.";
        }
        finally
        {
            IsRecallBusy = false;
        }
    }

    public async Task UpdateRecallPreferenceAsync(bool enabled)
    {
        try
        {
            IsRecallBusy = true;
            RecallErrorMessage = string.Empty;
            var preference = await _conversationService.UpdateRecallPreferenceAsync(enabled);
            RecallEnabled = preference.Enabled;
            RecallAvailable = preference.Available;
        }
        catch (Exception exception)
        {
            _loggerService.Error(exception, "Failed to update conversation recall preference");
            RecallErrorMessage = "Conversation history preference could not be updated.";
        }
        finally
        {
            IsRecallBusy = false;
        }
    }

    public async Task LoadSummaryAsync()
    {
        var version = Interlocked.Increment(ref _summaryRequestVersion);
        try
        {
            IsSummaryBusy = true;
            SummaryErrorMessage = string.Empty;
            var page = await _memoryService.ListAsync(null, 1, null);
            if (version == _summaryRequestVersion) AllTotal = page.Total;
        }
        catch (Exception exception)
        {
            if (version != _summaryRequestVersion) return;
            _loggerService.Error(exception, "Failed to load memory summary");
            SummaryErrorMessage = "Unable to load the memory count. Try again.";
        }
        finally
        {
            if (version == _summaryRequestVersion) IsSummaryBusy = false;
        }
    }

    public Task<FreshChatDefault> GetChatDefaultAsync(CancellationToken cancellationToken = default) =>
        _memoryService.GetChatDefaultAsync(cancellationToken);

    public Task<FreshChatDefault> SetChatDefaultAsync(bool fresh, CancellationToken cancellationToken = default) =>
        _memoryService.SetChatDefaultAsync(fresh, cancellationToken);

    public Task<OrganizeMemoryReceipt> OrganizeAsync(string? projectId, CancellationToken cancellationToken = default) =>
        _memoryService.OrganizeAsync(projectId, cancellationToken);

    public Task<MemoryLearningPreference> GetLearningAsync(CancellationToken cancellationToken = default) =>
        _memoryService.GetLearningAsync(cancellationToken);

    public Task<MemoryLearningPreference> SetLearningAsync(bool enabled, CancellationToken cancellationToken = default) =>
        _memoryService.SetLearningAsync(enabled, cancellationToken);

    public Task<LearnedMemoryPage> ListLearnedAsync(string? cursor = null, CancellationToken cancellationToken = default) =>
        _memoryService.ListLearnedAsync(cursor, cancellationToken);

    public Task<MemoryRevisionReceipt> ChangeLearnedAsync(string id, LearnedMemoryChange change, CancellationToken cancellationToken = default) => _memoryService.ChangeLearnedAsync(id,change,cancellationToken);
    public Task ForgetLearnedAsync(string id, CancellationToken cancellationToken = default) =>
        _memoryService.ForgetLearnedAsync(id, cancellationToken);

    public async Task PrepareForManagerAsync()
    {
        CancelSearch();
        if (!string.IsNullOrEmpty(_searchText))
        {
            _searchText = string.Empty;
            OnPropertyChanged(nameof(SearchText));
            OnPropertyChanged(nameof(EmptyMessage));
            OnPropertyChanged(nameof(CountLabel));
        }

        ClearDisplayedPage();
        await LoadAsync(false);
    }

    public Task RefreshAsync()
    {
        CancelSearch();
        return LoadAsync(false);
    }

    public void CancelPendingRequests()
    {
        InvalidateRequests();
        IsBusy = false;
        IsLoadingMore = false;
        IsSummaryBusy = false;
    }

    public async Task<MemoryItem?> UpdateAsync(MemoryItem memory, string content)
    {
        InvalidatePendingPageLoad();
        try
        {
            IsBusy = true;
            var updated = await _memoryService.UpdateAsync(memory.Id, content.Trim());
            var index = Memories.IndexOf(memory);
            var stillMatches = string.IsNullOrWhiteSpace(SearchText)
                || updated.Content.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase);
            if (index >= 0 && stillMatches)
            {
                Memories.RemoveAt(index);
                InsertByCanonicalOrder(updated);
            }
            else if (index >= 0)
            {
                Memories.RemoveAt(index);
                Total = Math.Max(0, Total - 1);
            }
            ErrorMessage = string.Empty;
            return updated;
        }
        catch (DuplicateMemoryException) { throw; }
        catch (Exception exception) { HandleError(exception, "update memory"); return null; }
        finally { IsBusy = false; }
    }

    public async Task<bool> DeleteAsync(MemoryItem memory)
    {
        InvalidatePendingPageLoad();
        try
        {
            IsBusy = true;
            await _memoryService.DeleteAsync(memory.Id);
            Memories.Remove(memory);
            Total = Math.Max(0, Total - 1);
            AllTotal = Math.Max(0, AllTotal - 1);
            Interlocked.Increment(ref _summaryRequestVersion);
            IsSummaryBusy = false;
            SummaryErrorMessage = string.Empty;
            ErrorMessage = string.Empty;
            return true;
        }
        catch (Exception exception) { HandleError(exception, "delete memory"); return false; }
        finally { IsBusy = false; }
    }

    public async Task<bool> ClearAsync()
    {
        InvalidatePendingPageLoad();
        try
        {
            IsBusy = true;
            await _memoryService.ClearAsync();
            ClearDisplayedPage();
            AllTotal = 0;
            Interlocked.Increment(ref _summaryRequestVersion);
            IsSummaryBusy = false;
            SummaryErrorMessage = string.Empty;
            ErrorMessage = string.Empty;
            return true;
        }
        catch (Exception exception) { HandleError(exception, "clear memories"); return false; }
        finally { IsBusy = false; }
    }

    private async Task LoadAsync(bool append)
    {
        var version = Interlocked.Increment(ref _requestVersion);
        try
        {
            if (append) IsLoadingMore = true; else IsBusy = true;
            ErrorMessage = string.Empty;
            // Only cancel the search delay. Let a 401 refresh finish and discard stale pages by version.
            var page = await _memoryService.ListAsync(SearchText, PageSize, append ? _nextCursor : null, CancellationToken.None);
            if (version != _requestVersion) return;
            if (!append) Memories.Clear();
            foreach (var memory in page.Memories) Memories.Add(memory);
            Total = page.Total;
            if (string.IsNullOrWhiteSpace(SearchText))
            {
                Interlocked.Increment(ref _summaryRequestVersion);
                IsSummaryBusy = false;
                SummaryErrorMessage = string.Empty;
                AllTotal = page.Total;
            }
            _nextCursor = page.NextCursor;
            NotifyPageState();
        }
        catch (Exception exception)
        {
            if (version == _requestVersion) HandleError(exception, "load memories");
        }
        finally
        {
            if (version == _requestVersion)
            {
                IsBusy = false;
                IsLoadingMore = false;
            }
        }
    }

    private async Task ScheduleSearchAsync()
    {
        InvalidatePendingPageLoad();
        IsBusy = true;
        ErrorMessage = string.Empty;
        ClearDisplayedPage();
        _searchCancellation = new CancellationTokenSource();
        var token = _searchCancellation.Token;
        try
        {
            await Task.Delay(300, token);
            if (!token.IsCancellationRequested) await LoadAsync(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A newer search owns the result list.
        }
    }

    private void ClearDisplayedPage()
    {
        Memories.Clear();
        Total = 0;
        _nextCursor = null;
        NotifyPageState();
    }

    private void InvalidateRequests()
    {
        Interlocked.Increment(ref _requestVersion);
        Interlocked.Increment(ref _summaryRequestVersion);
        CancelSearch();
    }

    private void CancelSearch()
    {
        _searchCancellation?.Cancel();
        _searchCancellation?.Dispose();
        _searchCancellation = null;
    }

    private void InvalidatePendingPageLoad()
    {
        CancelSearch();
        Interlocked.Increment(ref _requestVersion);
        IsLoadingMore = false;
    }

    private void HandleError(Exception exception, string operation)
    {
        _loggerService.Error(exception, $"Failed to {operation}");
        ErrorMessage = $"Unable to {operation}. Try again.";
    }

    private void NotifyPageState()
    {
        OnPropertyChanged(nameof(HasMore));
        OnPropertyChanged(nameof(IsEmpty));
        (LoadMoreCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
    }

    private void InsertByCanonicalOrder(MemoryItem memory)
    {
        var insertionIndex = 0;
        while (insertionIndex < Memories.Count
            && CompareCanonicalOrder(Memories[insertionIndex], memory) <= 0)
        {
            insertionIndex++;
        }
        Memories.Insert(insertionIndex, memory);
    }

    private static int CompareCanonicalOrder(MemoryItem left, MemoryItem right)
    {
        var updatedComparison = Nullable.Compare(right.UpdatedAt, left.UpdatedAt);
        if (updatedComparison != 0) return updatedComparison;

        var createdComparison = Nullable.Compare(right.CreatedAt, left.CreatedAt);
        return createdComparison != 0
            ? createdComparison
            : string.CompareOrdinal(left.Id, right.Id);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        InvalidateRequests();
        GC.SuppressFinalize(this);
    }
}
