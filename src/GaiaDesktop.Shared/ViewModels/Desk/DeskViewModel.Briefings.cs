using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Insights;
using System.Globalization;

namespace GaiaDesktop.Shared.ViewModels.Desk;

public sealed record BriefingRow(MailBriefing Record, string Account)
{
    public string Schedule => $"{(Record.WeekdaysOnly ? "Weekdays" : "Every day")} at {Record.LocalTime} · {Record.TimeZone}";

    public string Scope => $"Unread in Inbox · previous {Record.LookbackHours} hours";

    public string LastCheck => Record.CheckedAt is { } at
        ? $"Last checked {at.LocalDateTime:g} · this PC’s time zone"
        : "No checks yet";

    public string Summary => Record.Status switch
    {
        "available" when Record.Unread is >= 0 and <= 100 && Record.Partial.HasValue
            => $"{(Record.Partial.Value ? "At least " : "")}{Record.Unread} unread",
        "scheduled" => "Scheduled",
        _ => "Count unavailable · check mailbox access and Insights"
    };
}

public sealed partial class DeskViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Home))]
    private bool briefingsOpen;

    [ObservableProperty]
    private BriefingRow[] briefings = [];

    [ObservableProperty]
    private TimeSpan briefingTime = TimeSpan.FromHours(9);

    [ObservableProperty]
    private bool briefingWeekdays = true;

    [ObservableProperty]
    private int briefingHours = 24;

    public IReadOnlyList<int> BriefingWindows { get; } = [12, 24];

    [RelayCommand]
    public Task OpenBriefingsAsync() => RunAsync(async token =>
    {
        ResetMail();
        BriefingsOpen = true;
        Mailboxes = accounts.Where(account => account.CanSearch("mail")).ToArray();
        var records = await insights.GetMailBriefingsAsync(token);
        EnsureCurrent(token);
        Briefings = records.Select(Briefing).ToArray();
        await LoadMailSettingsAsync(token);
    });

    private BriefingRow Briefing(MailBriefing record)
    {
        var sourceMailbox = Mailboxes.FirstOrDefault(row => row.Provider == record.Provider && row.Id == record.ProviderAccountId);
        return new(record, sourceMailbox?.Label ?? record.Provider + " · " + record.ProviderAccountId);
    }

    [RelayCommand]
    public Task ScheduleBriefingAsync() => RunAsync(async token =>
    {
        if (!BriefingsOpen || !CanSetFollowUp || Mailbox is not { Id: not null } selected || !Mailboxes.Contains(selected))
        {
            Message = "Choose a mailbox enabled in Insights first.";
            return;
        }

        if (Briefings.Any(item => item.Record.Provider == selected.Provider && item.Record.ProviderAccountId == selected.Id))
        {
            Message = "Remove the existing briefing for this mailbox to change its schedule.";
            return;
        }

        if (BriefingHours is not (12 or 24) || BriefingTime < TimeSpan.Zero || BriefingTime >= TimeSpan.FromDays(1))
        {
            Message = "Choose a time and a 12 or 24 hour window.";
            return;
        }

        var localTime = BriefingTime.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        var request = new MailBriefingRequest(selected.Provider, selected.Id, FollowZone, localTime, BriefingHours, BriefingWeekdays);
        var record = await insights.ScheduleMailBriefingAsync(request, token);
        EnsureCurrent(token);
        Briefings = [Briefing(record), .. Briefings.Where(row => row.Record.Id != record.Id)];
        Mailbox = null;
        Message = "Briefing scheduled. Return here for the latest count.";
    });

    [RelayCommand]
    public Task RemoveBriefingAsync(BriefingRow row) => RunAsync(async token =>
    {
        if (!BriefingsOpen || !Briefings.Contains(row))
            return;
        if (!await insights.CancelMailBriefingAsync(row.Record.Id, token))
            throw new InvalidDataException();

        EnsureCurrent(token);
        Briefings = Briefings.Where(item => item.Record.Id != row.Record.Id).ToArray();
        Message = "Briefing removed. Your inbox is unchanged.";
    });
}
