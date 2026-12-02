using CommunityToolkit.Mvvm.ComponentModel;

namespace GaiaDesktop.Shared.ViewModels.ConnectedDevices;

public sealed class ConnectedDeviceHistoryRange : ObservableObject
{
    private DateTimeOffset? _fromDate = DateTimeOffset.Now;
    private DateTimeOffset? _toDate = DateTimeOffset.Now;
    private bool _useFrom;
    private bool _useTo;
    public bool UseFrom { get => _useFrom; set { if (SetProperty(ref _useFrom, value)) Changed(); } }
    public bool UseTo { get => _useTo; set { if (SetProperty(ref _useTo, value)) Changed(); } }
    private TimeSpan _fromTime;
    private TimeSpan _toTime;
    public DateTimeOffset? FromDate { get => _fromDate; set { if (SetProperty(ref _fromDate, value)) Changed(); } }
    public DateTimeOffset? ToDate { get => _toDate; set { if (SetProperty(ref _toDate, value)) Changed(); } }
    public TimeSpan FromTime { get => _fromTime; set { if (SetProperty(ref _fromTime, value)) Changed(); } }
    public TimeSpan ToTime { get => _toTime; set { if (SetProperty(ref _toTime, value)) Changed(); } }
    public DateTimeOffset? From => UseFrom ? Combine(FromDate, FromTime) : null;
    public DateTimeOffset? To => UseTo ? Combine(ToDate, ToTime) : null;
    public bool IsValid => (!UseFrom || FromDate.HasValue && !InvalidLocalTime(FromDate, FromTime)) && (!UseTo || ToDate.HasValue && !InvalidLocalTime(ToDate, ToTime)) && !(From.HasValue && To.HasValue && From >= To);
    public string Error => IsValid ? string.Empty : "Choose valid local times with the end later than the start.";
    public void Clear() { UseFrom = false; UseTo = false; FromDate = DateTimeOffset.Now; ToDate = DateTimeOffset.Now; FromTime = TimeSpan.Zero; ToTime = TimeSpan.Zero; }

    public sealed record Snapshot(bool UseFrom, bool UseTo, DateTimeOffset? FromDate, DateTimeOffset? ToDate, TimeSpan FromTime, TimeSpan ToTime);
    public Snapshot Capture() => new(UseFrom, UseTo, FromDate, ToDate, FromTime, ToTime);
    public void Restore(Snapshot snapshot)
    {
        FromDate = snapshot.FromDate;
        ToDate = snapshot.ToDate;
        FromTime = snapshot.FromTime;
        ToTime = snapshot.ToTime;
        UseFrom = snapshot.UseFrom;
        UseTo = snapshot.UseTo;
    }

    private void Changed() { OnPropertyChanged(nameof(IsValid)); OnPropertyChanged(nameof(Error)); }
    private static DateTimeOffset? Combine(DateTimeOffset? date, TimeSpan time)
    {
        if (!date.HasValue) return null;
        var local = DateTime.SpecifyKind(date.Value.Date.Add(time), DateTimeKind.Unspecified);
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local)).ToUniversalTime();
    }
    private static bool InvalidLocalTime(DateTimeOffset? date, TimeSpan time) =>
        date.HasValue && TimeZoneInfo.Local.IsInvalidTime(DateTime.SpecifyKind(date.Value.Date.Add(time), DateTimeKind.Unspecified));
}
