using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Media;
using GaiaDesktop.Shared.Events;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Files;
using GaiaDesktop.Shared.Services.Media;
using GaiaDesktop.Shared.Models.Dialogs;
using GaiaDesktop.Shared.Models.Files;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public sealed class LibraryPageViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject, IDisposable
{
    private readonly IMediaService _mediaService;
    private readonly IInAppNotificationService _notificationService;
    private readonly IDialogService _dialogService;
    private readonly IEventAggregator _eventAggregator;
    private readonly IFileDownloadService _fileDownloadService;
    private readonly ILoggerService _loggerService;
    private readonly ConcurrentDictionary<string, Lazy<Task>> _mediaRefreshes = new();
    private readonly ConcurrentDictionary<string, byte> _mediaRefreshAttempts = new();
    private ObservableCollection<MediaDto> _items = new();
    private ObservableCollection<MediaDto> _selectedItems = new();
    private string? _nextCursor;
    private string _selectedType = "all";
    private string _sortOrder = "newest";
    private string _searchQuery = string.Empty;
    private bool _isLoading;
    private long _queryRevision;

    public LibraryPageViewModel(
        IMediaService mediaService,
        IInAppNotificationService notificationService,
        IDialogService dialogService,
        IEventAggregator eventAggregator,
        IFileDownloadService fileDownloadService,
        ILoggerService loggerService)
    {
        _mediaService = mediaService;
        _notificationService = notificationService;
        _dialogService = dialogService;
        _eventAggregator = eventAggregator;
        _fileDownloadService = fileDownloadService;
        _loggerService = loggerService;
        _eventAggregator.ImageGenerated += OnImageGenerated;

        RefreshCommand = new AsyncRelayCommand(() => LoadAsync(), () => !IsLoading);
        LoadMoreCommand = new AsyncRelayCommand(LoadMoreAsync, () => HasMore && !IsLoading);
        ApplyFiltersCommand = new AsyncRelayCommand(() => LoadAsync());
        RemoveFromLibraryCommand = new AsyncRelayCommand(RemoveSelectedFromLibraryAsync, () => HasSelection && !IsLoading);
        DeletePermanentlyCommand = new AsyncRelayCommand(DeleteSelectedPermanentlyAsync, () => HasSelection && !IsLoading);
        DownloadCommand = new AsyncRelayCommand(DownloadSelectedAsync, () => HasSelection && !IsLoading);
        ShowGenerateImageDialogCommand = new AsyncRelayCommand(() => _dialogService.ShowGenerateImageDialogAsync());
        _selectedItems.CollectionChanged += SelectedItems_CollectionChanged;
    }

    public ObservableCollection<MediaDto> Items
    {
        get => _items;
        private set
        {
            SetProperty(ref _items, value);
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    public ObservableCollection<MediaDto> SelectedItems
    {
        get => _selectedItems;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(_selectedItems, value)) return;

            _selectedItems.CollectionChanged -= SelectedItems_CollectionChanged;
            if (SetProperty(ref _selectedItems, value))
            {
                _selectedItems.CollectionChanged += SelectedItems_CollectionChanged;
                NotifySelectionStateChanged();
            }
        }
    }

    public string SelectedType
    {
        get => _selectedType;
        set => SetProperty(ref _selectedType, value);
    }

    public string SortOrder
    {
        get => _sortOrder;
        set => SetProperty(ref _sortOrder, value);
    }

    public string SearchQuery
    {
        get => _searchQuery;
        set => SetProperty(ref _searchQuery, value);
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            SetProperty(ref _isLoading, value);
            OnPropertyChanged(nameof(IsEmpty));
            (RefreshCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
            (LoadMoreCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
            NotifySelectionCommandsCanExecuteChanged();
        }
    }

    public bool IsEmpty => !IsLoading && Items.Count == 0;
    public bool HasMore => !string.IsNullOrWhiteSpace(_nextCursor);
    public bool HasSelection => SelectedItems.Count > 0;

    public ICommand RefreshCommand { get; }
    public ICommand LoadMoreCommand { get; }
    public ICommand ApplyFiltersCommand { get; }
    public ICommand RemoveFromLibraryCommand { get; }
    public ICommand DeletePermanentlyCommand { get; }
    public ICommand DownloadCommand { get; }
    public ICommand ShowGenerateImageDialogCommand { get; }

    public async Task LoadAsync()
    {
        var revision = ++_queryRevision;
        IsLoading = true;
        try
        {
            var page = await _mediaService.ListAsync(CreateQuery());
            if (revision != _queryRevision) return;
            _mediaRefreshAttempts.Clear();
            Items = new ObservableCollection<MediaDto>(page.Items);
            SetNextCursor(page.NextCursor);
        }
        catch (Exception error)
        {
            if (revision != _queryRevision) return;
            _loggerService.Error(error, "Failed to load the media Library");
            _notificationService.Display("The media Library is unavailable right now.");
        }
        finally
        {
            if (revision == _queryRevision) IsLoading = false;
        }
    }

    public async Task FocusItemAsync(string mediaId)
    {
        try
        {
            var media = await _mediaService.GetAsync(mediaId);
            var index = Items.ToList().FindIndex(item => item.Id == mediaId);
            if (index >= 0) Items.RemoveAt(index);
            Items.Insert(0, media);
            SelectedItems.Clear();
            SelectedItems.Add(media);
        }
        catch { _notificationService.Display("This media item is no longer available."); }
    }

    public async Task RefreshItemAsync(string mediaId)
    {
        if (!_mediaRefreshAttempts.TryAdd(mediaId, 0))
        {
            return;
        }

        var requestedRefresh = new Lazy<Task>(
            () => RefreshItemCoreAsync(mediaId),
            LazyThreadSafetyMode.ExecutionAndPublication);
        var activeRefresh = _mediaRefreshes.GetOrAdd(mediaId, requestedRefresh);

        try
        {
            await activeRefresh.Value;
        }
        finally
        {
            _mediaRefreshes.TryRemove(
                new KeyValuePair<string, Lazy<Task>>(mediaId, activeRefresh));
        }
    }

    public void MarkItemDeliverySucceeded(string mediaId)
    {
        _mediaRefreshAttempts.TryRemove(mediaId, out _);
    }

    private async Task RefreshItemCoreAsync(string mediaId)
    {
        try
        {
            var refreshed = await _mediaService.GetAsync(mediaId);
            var index = Items.ToList().FindIndex(item => item.Id == mediaId);
            if (index >= 0) Items[index] = refreshed;
        }
        catch (Exception error)
        {
            _loggerService.Error(error, "Failed to refresh a media delivery URL");
            _notificationService.Display("This media item is no longer available.");
        }
    }

    private async Task LoadMoreAsync()
    {
        if (!HasMore || IsLoading) return;
        var revision = _queryRevision;
        IsLoading = true;
        try
        {
            var query = CreateQuery();
            query.Cursor = _nextCursor;
            var page = await _mediaService.ListAsync(query);
            if (revision != _queryRevision) return;
            foreach (var item in page.Items.Where(item => Items.All(existing => existing.Id != item.Id))) Items.Add(item);
            SetNextCursor(page.NextCursor);
            OnPropertyChanged(nameof(IsEmpty));
        }
        catch (Exception error)
        {
            if (revision != _queryRevision) return;
            _loggerService.Error(error, "Failed to load more media");
            _notificationService.Display("Could not load more media.");
        }
        finally
        {
            if (revision == _queryRevision) IsLoading = false;
        }
    }

    private async Task RemoveSelectedFromLibraryAsync()
    {
        if (SelectedItems.Count == 0) return;
        if (!await _dialogService.ShowDeleteDialogAsync(new DeleteConfirmationRequest(
                "Remove from Library?",
                "Hide the selected media from your Media Library? The stored media is not deleted, and references in conversations or runs remain available.",
                "Remove"))) return;

        foreach (var item in SelectedItems.ToList())
        {
            try
            {
                await _mediaService.RemoveFromLibraryAsync(item.Id);
                Items.Remove(item);
            }
            catch (Exception error)
            {
                _loggerService.Error(error, "Failed to remove media from the Library");
                _notificationService.Display("Could not remove one or more items from the Library.");
            }
        }
        SelectedItems.Clear();
        OnPropertyChanged(nameof(IsEmpty));
    }

    private async Task DeleteSelectedPermanentlyAsync()
    {
        if (SelectedItems.Count == 0) return;
        if (!await _dialogService.ShowDeleteDialogAsync(new DeleteConfirmationRequest(
                "Delete media permanently?",
                "Permanently delete the selected media from GAIA? This cannot be undone. Media still referenced by a conversation or run cannot be deleted.",
                "Delete permanently"))) return;
        foreach (var item in SelectedItems.ToList())
        {
            try
            {
                await _mediaService.DeleteAsync(item.Id);
                Items.Remove(item);
            }
            catch (MediaServiceException error) when (error.Code == "media_in_use")
            {
                _notificationService.Display("This media is still used by a Conversation or Run. Remove it from the Library instead.");
            }
            catch (Exception error)
            {
                _loggerService.Error(error, "Failed to delete media permanently");
                _notificationService.Display("Could not permanently delete one or more media items.");
            }
        }
        SelectedItems.Clear();
        OnPropertyChanged(nameof(IsEmpty));
    }

    private async Task DownloadSelectedAsync()
    {
        if (SelectedItems.Count == 0) return;
        var files = new List<FileDownloadRequest>();
        foreach (var selected in SelectedItems.ToList())
        {
            var current = selected;
            if (selected.SignedUrlExpiresAt <= DateTimeOffset.UtcNow.AddSeconds(30))
            {
                current = await _mediaService.GetAsync(selected.Id);
                var index = Items.ToList().FindIndex(item => item.Id == selected.Id);
                if (index >= 0) Items[index] = current;
            }
            files.Add(new FileDownloadRequest(current.SignedUrl, current.FileName, current.MimeType));
        }
        await _fileDownloadService.DownloadFilesToFolderAsync(files);
    }

    private MediaListQuery CreateQuery() => new()
    {
        Limit = 48,
        Type = SelectedType == "all" ? null : SelectedType,
        Query = string.IsNullOrWhiteSpace(SearchQuery) ? null : SearchQuery.Trim(),
        Sort = SortOrder,
    };

    private void SetNextCursor(string? value)
    {
        _nextCursor = value;
        OnPropertyChanged(nameof(HasMore));
        (LoadMoreCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
    }

    private void SelectedItems_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        NotifySelectionStateChanged();

    private void NotifySelectionStateChanged()
    {
        OnPropertyChanged(nameof(HasSelection));
        NotifySelectionCommandsCanExecuteChanged();
    }

    private void NotifySelectionCommandsCanExecuteChanged()
    {
        (DownloadCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
        (RemoveFromLibraryCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
        (DeletePermanentlyCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
    }

    private async void OnImageGenerated(object? sender, ImageGeneratedEvent args)
    {
        try
        {
            await LoadAsync();
        }
        catch (Exception error)
        {
            _loggerService.Error(error, "Failed to refresh the Library after image generation");
        }
    }

    public void Dispose()
    {
        _queryRevision++;
        _eventAggregator.ImageGenerated -= OnImageGenerated;
        _selectedItems.CollectionChanged -= SelectedItems_CollectionChanged;
        GC.SuppressFinalize(this);
    }
}
