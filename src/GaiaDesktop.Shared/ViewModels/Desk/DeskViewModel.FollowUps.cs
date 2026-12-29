using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Insights;
using Gaia.Sdk.Integrations.Desk;

namespace GaiaDesktop.Shared.ViewModels.Desk;

public sealed record FollowUpRow(MailFollowUp Record, string Account)
{
    public DeskMessage Original => new(Record.Provider, Record.ProviderAccountId, Record.MessageId);

    public string Summary => Record.Status switch
    {
        "waiting" => "Waiting for a reply",
        "reply" => "Matching reply detected · tracking stopped",
        "due" => "Time to follow up",
        "check" => "Check the thread · tracking stopped",
        "expired" => "Follow-up expired",
        _ => "Couldn’t verify · check account permissions"
    };

    public string Schedule => TimeZoneInfo.TryFindSystemTimeZoneById(Record.TimeZone, out var zone)
        ? $"Due {TimeZoneInfo.ConvertTime(Record.DueAt, zone):g} · {Record.TimeZone}"
        : $"Due {Record.DueAt.LocalDateTime:g} · this PC’s time zone";

    public string LastCheck => Record.CheckedAt is { } at
        ? $"Last checked {at.LocalDateTime:g} · this PC’s time zone"
        : "Not checked yet";
}

public sealed partial class DeskViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Home))]
    private bool following;

    [ObservableProperty]
    private FollowUpRow[] followUps = [];

    [ObservableProperty]
    private DeskAccount[] mailboxes = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMailbox))]
    private DeskAccount? mailbox;

    [ObservableProperty]
    private DeskEntry[] sentMessages = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSentMessage))]
    private DeskEntry? selectedSent;

    [ObservableProperty]
    private DateTimeOffset? followDate;

    [ObservableProperty]
    private TimeSpan followTime;

    [ObservableProperty]
    private string followZone = "UTC";

    [ObservableProperty]
    private bool canSetFollowUp;

    public bool HasMailbox => Mailbox != null;

    public bool HasSentMessage => SelectedSent != null;

    partial void OnMailboxChanged(DeskAccount? value)
    {
        ClearSentMessages();
        Message = "";
    }

    partial void OnSelectedSentChanged(DeskEntry? value) => Message = "";

    private void ClearSentMessages()
    {
        SentMessages = [];
        SelectedSent = null;
    }

    private void ResetMail()
    {
        BriefingsOpen = false;
        Briefings = [];
        BriefingHours = 24;
        BriefingWeekdays = true;
        BriefingTime = TimeSpan.FromHours(9);
        Following = false;
        Mailbox = null;
        Mailboxes = [];
        FollowUps = [];
        CanSetFollowUp = false;
        ClearSentMessages();
    }

    [RelayCommand]
    public Task OpenFollowUpsAsync() => RunAsync(async token =>
    {
        ResetMail();
        Following = true;
        Mailboxes = accounts.Where(account => account.CanSearch("mail")).ToArray();
        var records = await insights.GetMailFollowUpsAsync(token);
        EnsureCurrent(token);
        FollowUps = records.Select(Row).ToArray();
        await LoadMailSettingsAsync(token);
    });

    private async Task LoadMailSettingsAsync(CancellationToken token)
    {
        var preferences = await insights.GetPreferencesAsync(token);
        EnsureCurrent(token);

        if (!preferences.Enabled || preferences.Paused || preferences.Shadow == true
            || !preferences.Categories.Contains("follow_up") || Mailboxes.Length == 0
            || !preferences.Sources.Any(source => source.StartsWith("mail:", StringComparison.Ordinal)))
        {
            Message = "Enable Insights, follow-ups and a mailbox in Insights settings first.";
            return;
        }

        FollowZone = preferences.TimeZone;
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(FollowZone, out var zone))
        {
            Message = "Choose a supported time zone in Insights settings first.";
            return;
        }

        FollowDate = TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone).AddDays(2);
        FollowTime = TimeSpan.FromHours(9);
        CanSetFollowUp = true;
    }

    private FollowUpRow Row(MailFollowUp record)
    {
        var account = Mailboxes.FirstOrDefault(row => row.Provider == record.Provider && row.Id == record.ProviderAccountId);
        return new(record, account?.Label ?? record.Provider + " · " + record.ProviderAccountId);
    }

    [RelayCommand]
    public Task FindSentAsync() => RunAsync(async token =>
    {
        if (!Following || !CanSetFollowUp || Mailbox is not { Id: not null } selected || !Mailboxes.Contains(selected))
        {
            Message = "Choose the mailbox you enabled in Insights.";
            return;
        }

        ClearSentMessages();
        var matches = await client.SearchAsync("mail", selected.Provider, selected.Id, "in:sent", token);
        EnsureCurrent(token);
        if (selected != Mailbox || !Following)
            return;

        SentMessages = matches.Entries.Where(item => item.Kind == "mail" && !string.IsNullOrWhiteSpace(item.Version)
            && item.FollowUpEmail != null && !DeskValidation.InvalidAddress(item.FollowUpEmail)).ToArray();
        Message = SentMessages.Length == 0
            ? "No eligible single-recipient message among the latest sent items."
            : "Choose one sent message. Only recent single-recipient messages are shown.";
    });

    [RelayCommand]
    public Task FollowAsync() => RunAsync(async token =>
    {
        if (!Following || !CanSetFollowUp || Mailbox is not { Id: not null } account
            || SelectedSent is not { Version: not null, FollowUpEmail: not null } sentMessage
            || !SentMessages.Contains(sentMessage)
            || !TimeZoneInfo.TryFindSystemTimeZoneById(FollowZone, out var zone))
            return;

        if (FollowDate == null || FollowTime < TimeSpan.Zero || FollowTime >= TimeSpan.FromDays(1))
        {
            Message = "Choose a due date and time within the next 90 days.";
            return;
        }

        var local = DateTime.SpecifyKind(FollowDate.Value.Date + FollowTime, DateTimeKind.Unspecified);
        var now = time.GetUtcNow();
        if (zone.IsAmbiguousTime(local) || zone.IsInvalidTime(local))
        {
            Message = "The clocks change at this time. Choose an unambiguous time.";
            return;
        }

        var due = TimeZoneInfo.ConvertTimeToUtc(local, zone);
        if (due <= now || due > now.AddDays(90))
        {
            Message = "Choose a future date within the next 90 days.";
            return;
        }

        var row = await insights.FollowMailAsync(new(account.Provider, account.Id, sentMessage.Id, sentMessage.Version,
            sentMessage.FollowUpEmail, due, FollowZone), token);
        EnsureCurrent(token);
        FollowUps = [Row(row), .. FollowUps.Where(item => item.Record.Id != row.Id)];
        ClearSentMessages();
        Message = "Following this thread. GAIA won’t send a reply.";
    });

    [RelayCommand]
    public Task StopFollowingAsync(FollowUpRow row) => RunAsync(async token =>
    {
        if (!Following || !FollowUps.Contains(row))
            return;

        if (!await insights.CancelMailFollowUpAsync(row.Record.Id, token))
            throw new InvalidDataException();

        EnsureCurrent(token);
        FollowUps = FollowUps.Where(item => item.Record.Id != row.Record.Id).ToArray();
        Message = "Follow-up removed. The messages are unchanged.";
    });
}
