using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace GaiaDesktop.Shared.ViewModels.ConnectedDevices;

public sealed class ConnectedDeviceBrowserViewModel : ObservableObject
{
    private const string AnyStatusLabel = "Any status";

    private IReadOnlyList<ConnectedDeviceViewModel> _devices = [];
    private string _search = string.Empty;
    private string _status = AnyStatusLabel;
    private string _sort = "Status and activity";
    private bool _attentionOnly;

    public ConnectedDeviceBrowserViewModel()
    {
        ClearFiltersCommand = new RelayCommand(() => { Search = string.Empty; Status = AnyStatusLabel; AttentionOnly = false; });
        ToggleDetailsCommand = new RelayCommand(() =>
        {
            var expand = !VisibleDevices.All(device => device.DetailsExpanded);
            foreach (var device in VisibleDevices) device.DetailsExpanded = expand;
        });
    }

    public string Search { get => _search; set { if (SetProperty(ref _search, value)) Refresh(); } }
    public string Status { get => _status; set { if (SetProperty(ref _status, value)) Refresh(); } }
    public string Sort { get => _sort; set { if (SetProperty(ref _sort, value)) Refresh(); } }
    public bool AttentionOnly { get => _attentionOnly; set { if (SetProperty(ref _attentionOnly, value)) Refresh(); } }
    public IReadOnlyList<string> Statuses { get; } = [AnyStatusLabel, "Online", "Offline"];
    public IReadOnlyList<string> Sorts { get; } = ["Status and activity", "Name (A–Z)", "Last seen (newest first)", "Needs attention first"];
    public IRelayCommand ClearFiltersCommand { get; }
    public IRelayCommand ToggleDetailsCommand { get; }
    public bool HasFilters => !string.IsNullOrWhiteSpace(Search) || Status != AnyStatusLabel || AttentionOnly;
    public bool HasNoResults => VisibleDevices.Count == 0;
    public string ResultsText => $"{VisibleDevices.Count} {(VisibleDevices.Count == 1 ? "device" : "devices")} shown";
    public string EmptyTitle => HasFilters ? "No devices match these filters" : "No connected devices";
    public string EmptyDescription => HasFilters ? "Try another name, capability or status, or clear the filters." : "Start a local agent or enroll a headless device. Revoked devices are hidden unless you choose Show revoked.";
    public string ToggleDetailsText => VisibleDevices.Count > 0 && VisibleDevices.All(device => device.DetailsExpanded) ? "Collapse all details" : "Expand all details";

    public IReadOnlyList<ConnectedDeviceViewModel> VisibleDevices
    {
        get
        {
            var devices = _devices.Where(device =>
                (string.IsNullOrWhiteSpace(Search) || device.SearchText.Contains(Search.Trim(), StringComparison.OrdinalIgnoreCase)) &&
                (Status == AnyStatusLabel || string.Equals(device.Status, Status, StringComparison.OrdinalIgnoreCase)) &&
                (!AttentionOnly || device.DegradedComponentCount > 0));
            return (Sort switch
            {
                "Name (A–Z)" => devices.OrderBy(device => device.Title, StringComparer.CurrentCultureIgnoreCase),
                "Last seen (newest first)" => devices.OrderByDescending(device => device.LastSeenSortValue),
                "Needs attention first" => devices.OrderByDescending(device => device.NeedsAttention),
                _ => devices.OrderBy(device => device.StatusSortRank).ThenByDescending(device => device.ActivitySortValue),
            }).ThenBy(device => device.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }
    }

    public void SetDevices(IReadOnlyList<ConnectedDeviceViewModel> devices)
    {
        var expanded = _devices.Where(device => device.DetailsExpanded).Select(device => device.Id).ToHashSet();
        foreach (var device in _devices) device.PropertyChanged -= DevicePropertyChanged;
        _devices = devices;
        foreach (var device in _devices)
        {
            device.DetailsExpanded = expanded.Contains(device.Id);
            device.PropertyChanged += DevicePropertyChanged;
        }
        Refresh();
    }

    private void DevicePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ConnectedDeviceViewModel.DetailsExpanded)) OnPropertyChanged(nameof(ToggleDetailsText));
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(VisibleDevices));
        OnPropertyChanged(nameof(ResultsText));
        OnPropertyChanged(nameof(HasFilters));
        OnPropertyChanged(nameof(HasNoResults));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyDescription));
        OnPropertyChanged(nameof(ToggleDetailsText));
    }
}
