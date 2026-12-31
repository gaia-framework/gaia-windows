using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed partial class InsightOption(string id, string label, string description, bool selected) : ObservableObject
{
    public string Id => id;

    public string Label => label;

    public string Description => description;

    public bool CanChoose { get; init; } = true;

    [ObservableProperty]
    public partial bool Selected { get; set; } = selected;
}

/// <summary>Edits a revision-bound local copy. Opening settings grants nothing.</summary>
public sealed partial class InsightSettings : ObservableObject
{
    private static readonly Dictionary<string, string> CategoryNames = new()
    {
        ["commitment"] = "Commitments",
        ["dependency"] = "Dependencies",
        ["meeting"] = "Meeting preparation",
        ["follow_up"] = "Follow-ups",
        ["failure"] = "Failures",
        ["trend"] = "Trends",
        ["automation"] = "Automation opportunities",
        ["conflict"] = "Conflicts",
        ["device"] = "Device updates",
        ["recommendation"] = "Recommendations"
    };

    private readonly InsightPreferences original;

    public InsightSettings(InsightPreferences preferences, IEnumerable<InsightSource> sources, bool modelAvailable,
        bool notificationsAvailable = true, bool voiceAvailable = true, int? modelRequestCeiling = null,
        int? notificationCeiling = null, bool serverShadow = false, Func<DateTimeOffset>? clock = null,
        bool actionsAvailable = true)
    {
        original = preferences;
        now = clock ?? (() => DateTimeOffset.UtcNow);
        ServerShadow = serverShadow;
        Enabled = preferences.Enabled;
        Paused = preferences.Paused;
        Shadow = preferences.Shadow == true;
        RespectAvailability = preferences.RespectAvailability == true;
        Level = Array.IndexOf(LevelValues, preferences.Level);
        ZoneEditor = new(preferences.TimeZone, now);
        QuietStart = Parse(preferences.QuietStart);
        QuietEnd = Parse(preferences.QuietEnd);
        NotificationCeiling = Limit(notificationCeiling);
        DailyLimit = Math.Clamp(preferences.DailyLimit, 0, NotificationCeiling);
        if (preferences.FocusUntil is { } until && until > now())
        {
            FocusChoices = [.. FocusChoices, $"Keep until {until.ToLocalTime():g} (device time)"];
            FocusChoice = 4;
        }
        HasModelLimit = modelRequestCeiling is >= 0 and <= 1000;
        ModelRequestCeiling = HasModelLimit ? modelRequestCeiling.GetValueOrDefault() : 0;
        DailyModelLimit = Math.Clamp(preferences.DailyModelLimit ?? ModelRequestCeiling, 0, ModelRequestCeiling);
        ScheduleBriefing = preferences.BriefingTime != null;
        BriefingTime = Parse(preferences.BriefingTime ?? "08:30");
        Voice = preferences.Voice;
        Model = preferences.Model;
        CanChangeModel = modelAvailable || Model;
        Toast = preferences.Toast;
        Push = preferences.Push;
        CanChangeToast = notificationsAvailable || Toast;
        CanChangePush = notificationsAvailable || Push;
        CanChangeVoice = voiceAvailable || Voice;
        DeliveryNote = DescribeAvailability(notificationsAvailable, voiceAvailable);

        Categories = CategoryNames.Keys.Union(preferences.Categories)
            .Select(key => new InsightOption(key, CategoryNames.GetValueOrDefault(key, key), "", preferences.Categories.Contains(key)))
            .ToList();

        var available = sources.DistinctBy(source => source.Id).ToList();
        Sources = BuildSourceOptions(available, preferences);

        var scopes = available.Where(source => source.Kind is "assistant" or "project").Select(source => source.Id).ToHashSet();
        SourceOptions = Sources.Where(option => !scopes.Contains(option.Id) && !IsIntegration(option)).ToList();
        Integrations = Sources.Where(IsIntegration).ToList();
        Destinations = Sources.Where(option => scopes.Contains(option.Id)).ToList();
        WatchSelections();
        Personalize = preferences.Personalize;
        ReflectOnFeedback = preferences.ReflectOnFeedback == true && CanReflect;

        InitializeDateQuestions(preferences);

        if (Sources.FirstOrDefault(option => option.Id == "recall") is { } recall)
            recall.PropertyChanged += (_, _) => RefreshSemanticPermission();
        Investigate = preferences.Investigate;
        Semantic = CanChangeSemantic && preferences.Semantic == true;
        if (preferences.Reliability != null)
            Reliability = new(this, preferences.Reliability, actionsAvailable);
    }

    private void InitializeDateQuestions(InsightPreferences preferences)
    {
        if (HasDateQuestions)
        {
            if (Sources.FirstOrDefault(option => option.Id == "learned") is { } learned)
                learned.PropertyChanged += (_, _) => RefreshDateQuestions();
            Categories.First(option => option.Id == "commitment").PropertyChanged += (_, _) => RefreshDateQuestions();
            ClarifyDates = preferences.ClarifyDates == true;
        }
    }

    private void WatchSelections()
    {
        foreach (var option in Sources.Concat(Categories))
            option.PropertyChanged += (_, _) => OnPropertyChanged(nameof(SelectionSummary));

        if (HasReflections && Sources.FirstOrDefault(option => option.Id == "identity") is { } identity)
            identity.PropertyChanged += (_, _) => RefreshReflections();
    }

    private static List<InsightOption> BuildSourceOptions(List<InsightSource> available, InsightPreferences preferences)
    {
        return available.Select(source => new InsightOption(source.Id, source.Kind switch
            {
                "assistant" => $"Assistant · {source.Label}",
                "project" => $"Project · {source.Label}",
                _ => source.Label
            }, source.Description,
                preferences.Sources.Contains(source.Id))
            {
                CanChoose = source.Kind != "unavailable" || preferences.Sources.Contains(source.Id)
            })
            .Concat(preferences.Sources.Except(available.Select(source => source.Id))
                .Select(id => new InsightOption(id, "Unavailable source", "Clear to remove this permission.", true)))
            .ToList();
    }

    private static string DescribeAvailability(bool notificationsAvailable, bool voiceAvailable)
    {
        var note = (notificationsAvailable, voiceAvailable) switch
        {
            (false, false) => "This server has paused alerts, push notifications and voice offers.",
            (false, true) => "This server has paused alerts and push notifications.",
            (true, false) => "This server has paused voice offers.",
            _ => ""
        };
        if (note.Length > 0)
            note += " You can still clear saved permissions.";

        return note;
    }

    public InsightReliabilityEditor? Reliability { get; }

    public bool HasReliability => Reliability != null;

    internal static string[] LevelValues { get; } = ["minimal", "balanced", "proactive", "custom"];

    public string[] Levels { get; } = ["Minimal", "Balanced", "Proactive", "Custom"];

    public IReadOnlyList<InsightOption> Sources { get; }

    public IReadOnlyList<InsightOption> SourceOptions { get; }

    public IReadOnlyList<InsightOption> Integrations { get; }

    public bool HasIntegrations => Integrations.Count > 0;

    private static bool IsIntegration(InsightOption source)
    {
        var separator = source.Id.IndexOf(':');
        return separator >= 0 && source.Id[..separator] is "github" or "calendar" or "mail" or "document" or "device";
    }

    public IReadOnlyList<InsightOption> Destinations { get; }

    public string ScopeNote
    {
        get
        {
            if (Destinations.Count > 0)
                return "Each project or assistant has its own private view. Switch views with the inbox filters." +
                    (HasReliability ? " Project alerts need separate permission under Important alerts." : " These updates don’t trigger personal alerts.");

            return "No projects or assistants are available to add. Personal sources stay in your private inbox.";
        }
    }

    public IReadOnlyList<InsightOption> Categories { get; }

    public string SelectionSummary
    {
        get
        {
            var sources = SourceOptions.Concat(Integrations).Count(option => option.Selected);
            var topics = Categories.Count(option => option.Selected);
            if (sources == 0)
                return "No sources selected. Choose what GAIA can check in Connected sources.";
            if (topics == 0)
                return "No topics selected. Choose at least one under General behavior to receive updates.";

            var sourceCount = sources == 1 ? "1 source" : $"{sources} sources";
            var topicCount = topics == 1 ? "1 topic" : $"{topics} topics";
            return $"{sourceCount} · {topicCount} selected";
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PermissionNote))]
    [NotifyPropertyChangedFor(nameof(CanChangeDateQuestions))]
    [NotifyPropertyChangedFor(nameof(CanReflect))]
    public partial bool Enabled { get; set; }

    public bool HasDateQuestions => original.ClarifyDates.HasValue;

    public bool NeedsLearnedMemory => !Sources.Any(option => option.Id == "learned" && option.Selected);

    private bool DateSourcesSelected => !NeedsLearnedMemory && Categories.Any(option => option.Id == "commitment" && option.Selected);

    public bool CanChangeDateQuestions => HasDateQuestions && (ClarifyDates || (Enabled && DateSourcesSelected));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeDateQuestions))]
    public partial bool ClarifyDates { get; set; }

    private void RefreshDateQuestions()
    {
        if (!DateSourcesSelected)
            ClarifyDates = false;
        OnPropertyChanged(nameof(NeedsLearnedMemory));
        OnPropertyChanged(nameof(CanChangeDateQuestions));
    }

    public bool TurningOff => original.Enabled && !Enabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PermissionNote))]
    public partial bool Paused { get; set; }

    public bool HasShadow => original.Shadow.HasValue;

    public bool ServerShadow { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PermissionNote))]
    public partial bool Shadow { get; set; }

    public string PermissionNote => (Enabled, Paused) switch
    {
        (false, _) when original.Enabled => "Saving will remove Insights permissions, goals and history. To keep them, leave Insights on and pause checks.",
        (false, _) => "Turn on Insights and choose the sources you want GAIA to check. Save to start.",
        (true, true) => "While paused, GAIA stops checks and alerts and hides your inbox. Your permissions and history stay in place.",
        _ when ServerShadow => "Your server currently requires Preview only. Changing your preference won’t make the inbox available until the server allows it.",
        _ when Shadow => "Switch off Preview only and save to see your inbox again.",
        _ when !original.Enabled => "Save to start checking selected sources. You can pause later without losing your goals or history.",
        _ => "Turning off Insights removes permissions, goals and history. To keep them, pause checks instead."
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LevelNote))]
    public partial int Level { get; set; }

    public string LevelNote => LevelValues.ElementAtOrDefault(Level) switch
    {
        "minimal" => "Check the inbox yourself or schedule a briefing. Individual alerts and voice offers stay off.",
        "proactive" => "Allow alerts for eligible updates, including those that can wait.",
        _ => HasReliability ? "Individual alerts are reserved for urgent and critical updates."
            : "Individual alerts are reserved for time-sensitive updates."
    };

    public InsightTimeZoneEditor ZoneEditor { get; }

    public string TimeZone
    {
        get => ZoneEditor.Text;
        set => ZoneEditor.Text = value;
    }

    public TimeSpan QuietStart { get; set; }

    public TimeSpan QuietEnd { get; set; }

    [ObservableProperty]
    public partial double DailyLimit { get; set; }

    public bool HasModelLimit { get; }

    public int ModelRequestCeiling { get; }

    public double DailyModelLimit { get; set; }

    public string ModelLimitNote => $"Your server allows up to {ModelRequestCeiling} requests per day. Zero stops Insights model requests, including semantic searches. Regular chats are unaffected.";

    public bool ScheduleBriefing { get; set; }

    public TimeSpan BriefingTime { get; set; }

    public bool Voice { get; set; }

    public bool CanChangeVoice { get; }

    public bool CanChangeToast { get; }

    public bool CanChangePush { get; }

    public string DeliveryNote { get; }

    [ObservableProperty]
    public partial bool Personalize { get; set; }

    partial void OnPersonalizeChanged(bool value) => RefreshReflections();

    public bool HasReflections => original.ReflectOnFeedback.HasValue;

    public bool CanReflect => HasReflections && Enabled && Personalize &&
        Sources.Any(option => option.Id == "identity" && option.Selected);

    [ObservableProperty]
    public partial bool ReflectOnFeedback { get; set; }

    private void RefreshReflections()
    {
        if (!CanReflect)
            ReflectOnFeedback = false;
        OnPropertyChanged(nameof(CanReflect));
    }

    public bool CanChangeModel { get; }

    public bool Model { get; set; }

    [ObservableProperty]
    public partial bool Investigate { get; set; }

    partial void OnInvestigateChanged(bool value) => RefreshSemanticPermission();

    [ObservableProperty]
    public partial bool Semantic { get; set; }

    public bool CanChangeSemantic => original.Semantic.HasValue && Investigate &&
        Sources.Any(option => option.Id == "recall" && option.Selected);

    private void RefreshSemanticPermission()
    {
        if (!CanChangeSemantic)
            Semantic = false;
        OnPropertyChanged(nameof(CanChangeSemantic));
    }

    public bool Toast { get; set; }

    public bool Push { get; set; }

    public InsightPreferences ToRequest()
    {
        var preserveZone = ValidateDelivery();

        var request = original with
        {
            Enabled = Enabled,
            Paused = Paused,
            Shadow = HasShadow ? Enabled && Shadow : null,
            RespectAvailability = HasAvailability ? Enabled && RespectAvailability : null,
            ReflectOnFeedback = HasReflections ? CanReflect && ReflectOnFeedback : null,
            Level = LevelValues.ElementAtOrDefault(Level) ?? original.Level,
            Categories = Selected(Categories),
            Sources = Selected(Sources),
            TimeZone = ZoneEditor.Zone?.Id ?? original.TimeZone,
            PreserveTimeZone = preserveZone,
            QuietStart = Format(QuietStart),
            QuietEnd = Format(QuietEnd),
            DailyLimit = (int)DailyLimit,
            DailyModelLimit = RequestedModelLimit(),
            BriefingTime = ScheduleBriefing ? Format(BriefingTime) : null,
            Voice = CanChangeVoice && Voice,
            ClarifyDates = RequestedDateQuestions(),
            Personalize = Personalize,
            Model = Model,
            Investigate = Investigate,
            Semantic = original.Semantic.HasValue ? CanChangeSemantic && Semantic : null,
            Toast = CanChangeToast && Toast,
            Push = CanChangePush && Push,
            Reliability = Reliability?.ToRequest()
        };
        if (HasFocus)
            return request with { FocusUntil = Enabled ? ResolveFocus() : null };

        return request;
    }

    private bool? RequestedDateQuestions()
    {
        return HasDateQuestions ? Enabled && DateSourcesSelected && ClarifyDates : null;
    }

    private int? RequestedModelLimit()
    {
        return HasModelLimit && (original.DailyModelLimit.HasValue || (int)DailyModelLimit != ModelRequestCeiling)
            ? (int)DailyModelLimit : null;
    }

    private bool ValidateDelivery()
    {
        // A legacy zone must never block pausing checks or withdrawing source permissions.
        var preserveZone = ZoneEditor.Zone == null && TimeZone == original.TimeZone;
        if (!preserveZone && ZoneEditor.Zone == null)
            throw new ArgumentException(ZoneEditor.Error);

        if (!double.IsInteger(DailyLimit) || DailyLimit < 0 || DailyLimit > NotificationCeiling)
            throw new ArgumentException($"In Delivery, set a whole number from 0 to {NotificationCeiling}. Use zero for no interruptions.");

        if (HasModelLimit && (!double.IsInteger(DailyModelLimit) || DailyModelLimit < 0 || DailyModelLimit > ModelRequestCeiling))
            throw new ArgumentException($"In Background activity, set a whole number from 0 to {ModelRequestCeiling}.");

        return preserveZone;
    }

    private static string[] Selected(IEnumerable<InsightOption> options) =>
        options.Where(item => item.Selected).Select(item => item.Id).ToArray();

    internal static TimeSpan Parse(string value) => TimeOnly.ParseExact(value, "HH:mm", CultureInfo.InvariantCulture).ToTimeSpan();

    internal static string Format(TimeSpan value) => TimeOnly.FromTimeSpan(value).ToString("HH:mm", CultureInfo.InvariantCulture);

    public static bool IsQuiet(InsightPreferences preferences, DateTimeOffset now)
    {
        if (InsightTimeZoneEditor.Resolve(preferences.TimeZone) is not { } zone)
            return true;

        var local = TimeZoneInfo.ConvertTime(now, zone).TimeOfDay;
        var start = Parse(preferences.QuietStart);
        var end = Parse(preferences.QuietEnd);

        return start > end ? local >= start || local < end : local >= start && local < end;
    }
}
