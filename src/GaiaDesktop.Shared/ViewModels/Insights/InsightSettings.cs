using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed partial class InsightOption(string id, string label, string description, bool selected) : ObservableObject
{
    public string Id => id;

    public string Label => label;

    public string Description => description;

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
        bool notificationsAvailable = true, bool voiceAvailable = true, int? modelRequestCeiling = null)
    {
        original = preferences;
        Enabled = preferences.Enabled;
        Paused = preferences.Paused;
        Level = Array.IndexOf(LevelValues, preferences.Level);
        TimeZone = preferences.TimeZone;
        QuietStart = Parse(preferences.QuietStart);
        QuietEnd = Parse(preferences.QuietEnd);
        DailyLimit = preferences.DailyLimit;
        HasModelLimit = modelRequestCeiling is >= 0 and <= 1000;
        ModelRequestCeiling = HasModelLimit ? modelRequestCeiling.GetValueOrDefault() : 0;
        DailyModelLimit = Math.Clamp(preferences.DailyModelLimit ?? ModelRequestCeiling, 0, ModelRequestCeiling);
        ScheduleBriefing = preferences.BriefingTime != null;
        BriefingTime = Parse(preferences.BriefingTime ?? "08:30");
        Voice = preferences.Voice;
        Personalize = preferences.Personalize;
        Model = preferences.Model;
        CanChangeModel = modelAvailable || Model;
        Toast = preferences.Toast;
        Push = preferences.Push;
        CanChangeToast = notificationsAvailable || Toast;
        CanChangePush = notificationsAvailable || Push;
        CanChangeVoice = voiceAvailable || Voice;
        DeliveryNote = (notificationsAvailable, voiceAvailable) switch
        {
            (false, false) => "This server has paused alerts, push notifications and voice offers.",
            (false, true) => "This server has paused alerts and push notifications.",
            (true, false) => "This server has paused voice offers.",
            _ => ""
        };
        if (DeliveryNote.Length > 0)
            DeliveryNote += " You can still clear saved permissions.";

        Categories = CategoryNames.Keys.Union(preferences.Categories)
            .Select(key => new InsightOption(key, CategoryNames.GetValueOrDefault(key, key), "", preferences.Categories.Contains(key)))
            .ToList();

        var available = sources.DistinctBy(source => source.Id).ToList();
        Sources = available.Select(source => new InsightOption(source.Id, source.Kind switch
            {
                "assistant" => $"Assistant · {source.Label}",
                "project" => $"Project · {source.Label}",
                _ => source.Label
            }, source.Description,
                preferences.Sources.Contains(source.Id)))
            .Concat(preferences.Sources.Except(available.Select(source => source.Id))
                .Select(id => new InsightOption(id, "Unavailable source", "Clear to remove this permission.", true)))
            .ToList();

        var scopes = available.Where(source => source.Kind is "assistant" or "project").Select(source => source.Id).ToHashSet();
        SourceOptions = Sources.Where(option => !scopes.Contains(option.Id)).ToList();
        Destinations = Sources.Where(option => scopes.Contains(option.Id)).ToList();

        if (HasDateQuestions)
        {
            if (Sources.FirstOrDefault(option => option.Id == "learned") is { } learned)
                learned.PropertyChanged += (_, _) => RefreshDateQuestions();
            Categories.First(option => option.Id == "commitment").PropertyChanged += (_, _) => RefreshDateQuestions();
            ClarifyDates = preferences.ClarifyDates == true;
        }

        if (Sources.FirstOrDefault(option => option.Id == "recall") is { } recall)
            recall.PropertyChanged += (_, _) => RefreshSemanticPermission();
        Investigate = preferences.Investigate;
        Semantic = CanChangeSemantic && preferences.Semantic == true;
    }

    internal static string[] LevelValues { get; } = ["minimal", "balanced", "proactive", "custom"];

    public string[] Levels { get; } = ["Minimal", "Balanced", "Proactive", "Custom"];

    public IReadOnlyList<InsightOption> Sources { get; }

    public IReadOnlyList<InsightOption> SourceOptions { get; }

    public IReadOnlyList<InsightOption> Destinations { get; }

    public string ScopeNote => Destinations.Count > 0
        ? "Each allowed project or assistant has its own private view. Switch views with the inbox filters. These updates don’t trigger personal alerts."
        : "No projects or assistants are available to add. Personal sources stay in your private inbox.";

    public IReadOnlyList<InsightOption> Categories { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PermissionNote))]
    [NotifyPropertyChangedFor(nameof(CanChangeDateQuestions))]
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

    public string PermissionNote => (Enabled, Paused) switch
    {
        (false, _) when original.Enabled => "Saving will remove Insights permissions and history. To keep them, leave Insights on and pause checks.",
        (false, _) => "Turn on Insights and choose the sources you want GAIA to check. Save to start.",
        (true, true) => "While paused, GAIA stops checks and alerts and hides your inbox. Your permissions and history stay in place.",
        _ => "Pause to stop checks and alerts temporarily. Turning off Insights removes permissions and history."
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LevelNote))]
    public partial int Level { get; set; }

    public string LevelNote => LevelValues.ElementAtOrDefault(Level) switch
    {
        "minimal" => "Check the inbox yourself or schedule a briefing. Individual alerts and voice offers stay off.",
        "proactive" => "Allow alerts for eligible updates, including those that can wait.",
        _ => "Individual alerts are reserved for time-sensitive updates."
    };

    public string TimeZone { get; set; }

    public TimeSpan QuietStart { get; set; }

    public TimeSpan QuietEnd { get; set; }

    public double DailyLimit { get; set; }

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

    public bool Personalize { get; set; }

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
        if (string.IsNullOrWhiteSpace(TimeZone) || !TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone.Trim(), out _))
            throw new ArgumentException("Choose a valid time zone, such as America/New_York.");

        if (!double.IsInteger(DailyLimit) || DailyLimit is < 0 or > 100)
            throw new ArgumentException("Set a whole number from 0 to 100. Use zero for no interruptions.");

        if (HasModelLimit && (!double.IsInteger(DailyModelLimit) || DailyModelLimit < 0 || DailyModelLimit > ModelRequestCeiling))
            throw new ArgumentException($"In Model use, set a whole number from 0 to {ModelRequestCeiling}.");

        return original with
        {
            Enabled = Enabled,
            Paused = Paused,
            Level = LevelValues.ElementAtOrDefault(Level) ?? original.Level,
            Categories = Selected(Categories),
            Sources = Selected(Sources),
            TimeZone = TimeZone.Trim(),
            QuietStart = Format(QuietStart),
            QuietEnd = Format(QuietEnd),
            DailyLimit = (int)DailyLimit,
            DailyModelLimit = HasModelLimit && (original.DailyModelLimit.HasValue || DailyModelLimit != ModelRequestCeiling)
                ? (int)DailyModelLimit : null,
            BriefingTime = ScheduleBriefing ? Format(BriefingTime) : null,
            Voice = CanChangeVoice && Voice,
            ClarifyDates = HasDateQuestions ? Enabled && DateSourcesSelected && ClarifyDates : null,
            Personalize = Personalize,
            Model = Model,
            Investigate = Investigate,
            Semantic = original.Semantic.HasValue ? CanChangeSemantic && Semantic : null,
            Toast = CanChangeToast && Toast,
            Push = CanChangePush && Push
        };
    }

    private static string[] Selected(IEnumerable<InsightOption> options) =>
        options.Where(item => item.Selected).Select(item => item.Id).ToArray();

    internal static TimeSpan Parse(string value) => TimeOnly.ParseExact(value, "HH:mm", CultureInfo.InvariantCulture).ToTimeSpan();

    internal static string Format(TimeSpan value) => TimeOnly.FromTimeSpan(value).ToString("HH:mm", CultureInfo.InvariantCulture);

    public static bool IsQuiet(InsightPreferences preferences, DateTimeOffset now)
    {
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(preferences.TimeZone, out var zone))
            return true;

        var local = TimeZoneInfo.ConvertTime(now, zone).TimeOfDay;
        var start = Parse(preferences.QuietStart);
        var end = Parse(preferences.QuietEnd);

        return start > end ? local >= start || local < end : local >= start && local < end;
    }
}
