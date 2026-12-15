using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.ViewModels.Insights;

/// <summary>Dialog-local changes. Only a valid, changed week can be submitted.</summary>
public sealed partial class InsightWorkHoursEditor : ObservableObject
{
    private readonly IReadOnlyList<InsightWorkday> original;

    public InsightWorkHoursEditor(IReadOnlyList<InsightWorkday> schedule, TimeZoneInfo? zone,
        string? editableZone = null, Func<DateTimeOffset>? now = null)
    {
        original = schedule.OrderBy(entry => entry.Day).ToArray();
        if (editableZone != null)
        {
            ZoneEditor = new(editableZone, now);
            ZoneEditor.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(InsightTimeZoneEditor.Text))
                    Validate();
            };
        }

        ZoneLabel = ZoneEditor == null
            ? $"GAIA plans all your goals in {zone?.Id}. Earlier end times fall on the next day."
            : "Working hours, quiet hours and briefings share this time zone. An earlier end time means the next day.";
        Days = Enumerable.Range(1, 7).Select(day => new InsightWorkdayRow(day,
            schedule.FirstOrDefault(item => item.Day == day))).ToArray();
        foreach (var row in Days)
            row.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName is nameof(row.Enabled) or nameof(row.Start) or nameof(row.End))
                    Validate();
            };
    }

    public InsightTimeZoneEditor? ZoneEditor { get; }

    public bool CanEditZone => ZoneEditor != null;

    public string ZoneLabel { get; }

    public IReadOnlyList<InsightWorkdayRow> Days { get; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    [ObservableProperty]
    public partial bool CanSave { get; private set; }

    private InsightWorkdayRow? FirstSelected => Days.FirstOrDefault(day => day.Enabled);

    public string CopyLabel => FirstSelected is { } source ? $"Copy {source.Name} to selected days" : "Copy hours to selected days";

    private bool CanCopy => FirstSelected is { } source && source.Start != source.End &&
        Days.Any(day => day.Enabled && (day.Start != source.Start || day.End != source.End));

    [RelayCommand(CanExecute = nameof(CanCopy))]
    private void CopyHours()
    {
        if (!CanCopy || FirstSelected is not { } source)
            return;

        foreach (var row in Days.Where(day => day.Enabled && day != source))
        {
            row.Start = source.Start;
            row.End = source.End;
        }
    }

    public void RestoreDefaults()
    {
        foreach (var row in Days)
        {
            row.Enabled = row.Day <= 5;
            row.Start = TimeSpan.FromHours(9);
            row.End = TimeSpan.FromHours(17);
        }
    }

    public InsightWorkday[]? Build() => Validate();

    private InsightWorkday[]? Validate()
    {
        var entries = Days.Where(row => row.Enabled).Select(row => row.Value).ToArray();
        Error = InsightWorkday.ValidationError(entries);
        CanSave = Error == null && (ZoneEditor == null || ZoneEditor.Zone != null) &&
            (ZoneEditor?.ChangedZone != null || !entries.SequenceEqual(original));
        OnPropertyChanged(nameof(CopyLabel));
        CopyHoursCommand.NotifyCanExecuteChanged();
        return CanSave ? entries : null;
    }

    public static string Summary(IReadOnlyList<InsightWorkday> schedule)
    {
        var sorted = schedule.OrderBy(entry => entry.Day).ToArray();
        var lines = new List<string>();
        for (var i = 0; i < sorted.Length; i++)
        {
            var entry = sorted[i];
            var days = DayLabel(entry.Day);
            while (i + 1 < sorted.Length && sorted[i + 1].Day == sorted[i].Day + 1 &&
                sorted[i + 1].Start == entry.Start && sorted[i + 1].End == entry.End)
                i++;

            if (sorted[i].Day != entry.Day)
                days += "–" + DayLabel(sorted[i].Day);

            var overnight = string.CompareOrdinal(entry.End, entry.Start) < 0 ? " next day" : "";
            lines.Add($"{days}  {entry.Start}–{entry.End}{overnight}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    internal static string DayLabel(int day) =>
        CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName((DayOfWeek)(day % 7));
}

public sealed partial class InsightWorkdayRow : ObservableObject
{
    public InsightWorkdayRow(int day, InsightWorkday? entry)
    {
        Day = day;
        Enabled = entry != null;
        Start = TimeOnly.ParseExact(entry?.Start ?? "09:00", "HH:mm", CultureInfo.InvariantCulture).ToTimeSpan();
        End = TimeOnly.ParseExact(entry?.End ?? "17:00", "HH:mm", CultureInfo.InvariantCulture).ToTimeSpan();
    }

    public int Day { get; }

    public string Label => InsightWorkHoursEditor.DayLabel(Day);

    public string Name => CultureInfo.CurrentCulture.DateTimeFormat.GetDayName((DayOfWeek)(Day % 7));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Overnight))]
    public partial bool Enabled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StartText), nameof(StartName), nameof(Overnight))]
    public partial TimeSpan Start { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EndText), nameof(EndName), nameof(Overnight))]
    public partial TimeSpan End { get; set; }

    public string StartText => Start.ToString(@"hh\:mm", CultureInfo.InvariantCulture);

    public string EndText => End.ToString(@"hh\:mm", CultureInfo.InvariantCulture);

    public string StartName => $"{Name} start, {StartText}";

    public string EndName => $"{Name} end, {EndText} {Overnight}";

    public string Overnight => Enabled && End < Start ? "next day" : "";

    internal InsightWorkday Value => new(Day, StartText, EndText);
}
