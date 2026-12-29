using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace GaiaDesktop.Shared.ViewModels.Insights;

/// <summary>Shared by Delivery and Working hours. Never guess a zone from an offset.</summary>
public sealed partial class InsightTimeZoneEditor : ObservableObject
{
    private static readonly Lazy<Task<string[]>> Zones = new(() => Task.Run(LoadZones));
    private readonly Func<DateTimeOffset> now;
    private readonly TimeZoneInfo? device;
    private readonly string original;

    public InsightTimeZoneEditor(string saved, Func<DateTimeOffset>? clock = null, TimeZoneInfo? local = null)
    {
        now = clock ?? (() => DateTimeOffset.UtcNow);
        original = saved;
        device = Normalize(local ?? TimeZoneInfo.Local);
        Text = saved;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview), nameof(DeviceNote), nameof(Error), nameof(ChangedZone))]
    public partial string Text { get; set; } = "";

    public TimeZoneInfo? Zone { get; private set; }

    public string? ChangedZone => Zone?.Id != original ? Zone?.Id : null;

    public string Error => Zone == null ? "Choose a named time zone such as America/New_York, or UTC." : "";

    public string Preview
    {
        get
        {
            if (Zone == null)
                return "";

            var local = TimeZoneInfo.ConvertTime(now(), Zone);
            return $"{local:ddd, MMM d} · {local:t} (UTC{local:zzz})";
        }
    }

    public string DeviceNote
    {
        get
        {
            if (device == null)
                return "Windows couldn’t match this device’s time zone. Choose a named zone or UTC.";

            if (Zone != null && !Zone.HasSameRules(device))
                return $"This device uses {device.Id}.";

            return "";
        }
    }

    public bool HasDevice => device != null;

    partial void OnTextChanged(string value) => Zone = Resolve(value);

    [RelayCommand(CanExecute = nameof(HasDevice))]
    private void UseDevice()
    {
        if (device != null)
            Text = device.Id;
    }

    public static TimeZoneInfo? Resolve(string? text)
    {
        var id = text?.Trim();
        if (string.IsNullOrEmpty(id) || id.Length > 100 ||
            !TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone))
            return null;

        return Normalize(zone);
    }

    private static TimeZoneInfo? Normalize(TimeZoneInfo zone)
    {
        if (zone.HasIanaId)
            return zone.Id is "UTC" or "GMT" || zone.Id.Contains('/') ? zone : null;

        // Some new or retired Windows keys validate locally without an ICU equivalent.
        if (!zone.Id.Contains(' ') || !TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ||
            !TimeZoneInfo.TryFindSystemTimeZoneById(iana, out var converted) || !zone.HasSameRules(converted))
            return null;

        return converted;
    }

    private static string[] LoadZones()
    {
        var zones = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "UTC", "GMT" };
        // A Windows key may have several IANA cities, e.g. New York and Toronto.
        var regions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
        {
            try
            {
                regions.Add(new RegionInfo(culture.Name).TwoLetterISORegionName);
            }
            catch (ArgumentException)
            {
                // Custom cultures need not have a geographical region.
            }
        }

        foreach (var zone in TimeZoneInfo.GetSystemTimeZones())
        {
            if (Normalize(zone) is { } named)
                zones.Add(named.Id);
            if (!zone.HasIanaId)
                foreach (var region in regions)
                    if (TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, region, out var id))
                        zones.Add(id);
        }

        return zones.Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static async Task<string[]> SearchAsync(string text)
    {
        var query = text.Trim().Replace(' ', '_');
        var matches = (await Zones.Value).Where(id => id.Contains(query, StringComparison.OrdinalIgnoreCase));
        if (Resolve(text) is { } exact)
            matches = matches.Prepend(exact.Id);

        return matches.Distinct(StringComparer.OrdinalIgnoreCase).Take(16).ToArray();
    }
}
