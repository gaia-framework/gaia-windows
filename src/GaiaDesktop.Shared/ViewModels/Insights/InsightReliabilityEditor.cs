using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.ViewModels.Insights;

/// <summary>Draft alert rules. Removing a prerequisite also removes its dependent permission.</summary>
public sealed partial class InsightReliabilityEditor : ObservableObject
{
    private const string ProjectPrefix = "project:";

    private readonly InsightSettings settings;
    private readonly InsightReliability saved;
    private readonly List<(InsightOption Grant, InsightOption Choice)> choices = [];

    internal InsightReliabilityEditor(InsightSettings settings, InsightReliability saved, bool actionsAvailable)
    {
        this.settings = settings;
        this.saved = saved;
        ActionsAvailable = actionsAvailable;
        Priorities = string.Join(Environment.NewLine, saved.Priorities);
        Reserve = saved.Reserve;
        BypassCooldown = saved.BypassCooldown;
        AllowBusy = saved.AllowBusy;
        CriticalQuiet = saved.CriticalQuiet;
        AutoReminders = saved.AutoReminders;
        LeadMinutes = saved.LeadMinutes;
        RetryLimit = saved.RetryLimit;
        RetryMinutes = saved.RetryMinutes == 0 ? 15 : saved.RetryMinutes;
        Planning = saved.Planning;
        PredictiveAlerts = saved.Planning && saved.PredictiveAlerts == true;
        EffortMinutes = saved.EffortMinutes;
        TravelMinutes = saved.TravelMinutes;
        DiscoverDependencies = saved.DiscoverDependencies;
        LearnOutcomes = saved.LearnOutcomes;
        LearnBehavior = CanLearn && saved.LearnBehavior == true;

        foreach (var category in settings.Categories)
            Track(category, category.Id, saved.CriticalCategories);
        foreach (var source in settings.Sources)
        {
            if (source.Id.StartsWith(ProjectPrefix, StringComparison.Ordinal))
                Track(source, source.Id[ProjectPrefix.Length..], saved.AlertProjects);
            else if (!source.Id.StartsWith("assistant:", StringComparison.Ordinal))
                Track(source, source.Id, saved.CriticalSources);
        }

        settings.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(settings.Personalize) or nameof(settings.Investigate))
                RefreshPermissions();
            if (args.PropertyName == nameof(settings.DailyLimit))
                OnPropertyChanged(nameof(ReserveNote));
        };
    }

    public bool ActionsAvailable { get; }

    public string Priorities { get; set; }

    public double Reserve { get; set; }

    public string ReserveNote => double.IsInteger(settings.DailyLimit)
        ? $"Set aside up to {Math.Clamp(settings.DailyLimit, 0, 10)} of your daily interruptions. This never raises your limit."
        : "Set your daily limit under Delivery first.";

    public bool BypassCooldown { get; set; }

    public bool AllowBusy { get; set; }

    public bool CriticalQuiet { get; set; }

    public IReadOnlyList<InsightOption> Categories => Active(option => settings.Categories.Contains(option));

    public IReadOnlyList<InsightOption> Sources => Active(option => settings.Sources.Contains(option) &&
        !option.Id.StartsWith(ProjectPrefix, StringComparison.Ordinal));

    public IReadOnlyList<InsightOption> Projects => Active(option => option.Id.StartsWith(ProjectPrefix, StringComparison.Ordinal));

    public bool HasCategories => Categories.Count > 0;

    public bool HasSources => Sources.Count > 0;

    public bool HasProjects => Projects.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSetReminders))]
    public partial bool AutoReminders { get; set; }

    public bool GrantingReminders => settings.Enabled && AutoReminders && !saved.AutoReminders;

    private bool ReminderSources => HasCategory("commitment") && HasSource("learned") && HasSource("activity");

    public bool CanSetReminders => AutoReminders || (ActionsAvailable && ReminderSources);

    public string ReminderNote
    {
        get
        {
            if (!ActionsAvailable)
                return "The server has paused automatic reminders. You can still revoke an existing permission.";

            if (ReminderSources)
                return "For new Personal commitments with a confirmed time and an eligible chat. Existing tasks stay scheduled when you turn this off.";

            return "Select Commitments under General. Allow Learned memory and Tasks and Watchers under Connected sources.";
        }
    }

    public double LeadMinutes { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRetries))]
    public partial double RetryLimit { get; set; }

    public bool HasRetries => RetryLimit > 0;

    public double RetryMinutes { get; set; }

    [ObservableProperty]
    public partial bool Planning { get; set; }

    public bool SupportsPredictiveAlerts => saved.PredictiveAlerts.HasValue;

    [ObservableProperty]
    public partial bool PredictiveAlerts { get; set; }

    partial void OnPlanningChanged(bool value)
    {
        if (!value)
            PredictiveAlerts = false;
    }

    public double EffortMinutes { get; set; }

    public double TravelMinutes { get; set; }

    public bool CanDiscover => settings.Investigate && HasCategory("dependency") &&
        settings.Sources.Any(source => source.Selected && source.Id.StartsWith("github:", StringComparison.Ordinal));

    [ObservableProperty]
    public partial bool DiscoverDependencies { get; set; }

    public bool CanLearn => settings.Personalize;

    [ObservableProperty]
    public partial bool LearnOutcomes { get; set; }

    public bool SupportsBehavior => saved.LearnBehavior.HasValue;

    [ObservableProperty]
    public partial bool LearnBehavior { get; set; }

    private void Track(InsightOption grant, string id, string[] selected)
    {
        var choice = new InsightOption(id, grant.Label, grant.Description, grant.Selected && selected.Contains(id));
        choices.Add((grant, choice));
        grant.PropertyChanged += (_, _) =>
        {
            if (!grant.Selected)
                choice.Selected = false;
            OnPropertyChanged(nameof(Categories));
            OnPropertyChanged(nameof(Sources));
            OnPropertyChanged(nameof(Projects));
            OnPropertyChanged(nameof(HasCategories));
            OnPropertyChanged(nameof(HasSources));
            OnPropertyChanged(nameof(HasProjects));
            RefreshPermissions();
        };
    }

    private void RefreshPermissions()
    {
        if (!CanLearn)
        {
            LearnOutcomes = false;
            LearnBehavior = false;
        }
        if (!CanDiscover)
            DiscoverDependencies = false;
        if (!ReminderSources)
            AutoReminders = false;
        OnPropertyChanged(nameof(CanLearn));
        OnPropertyChanged(nameof(CanDiscover));
        OnPropertyChanged(nameof(CanSetReminders));
        OnPropertyChanged(nameof(ReminderNote));
    }

    private bool HasCategory(string id) => settings.Categories.Any(item => item.Id == id && item.Selected);

    private bool HasSource(string id) => settings.Sources.Any(item => item.Id == id && item.Selected);

    private List<InsightOption> Active(Func<InsightOption, bool> match) =>
        choices.Where(pair => pair.Grant.Selected && match(pair.Grant)).Select(pair => pair.Choice).ToList();

    private static string[] Checked(IReadOnlyList<InsightOption> options) =>
        options.Where(item => item.Selected).Select(item => item.Id).ToArray();

    private static int Whole(double value, int minimum, int maximum, string label)
    {
        if (!double.IsInteger(value) || value < minimum || value > maximum)
            throw new ArgumentException($"Set {label} to a whole number from {minimum} to {maximum}.");
        return (int)value;
    }

    private string[] ParsePriorities()
    {
        var lines = Priorities.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length > 10 || lines.Any(line => line.Length > 140 || line.Any(char.IsControl)))
            throw new ArgumentException("Use up to 10 priorities of 140 characters each, one per line.");
        if (lines.Distinct(StringComparer.OrdinalIgnoreCase).Count() != lines.Length)
            throw new ArgumentException("List each priority only once.");

        return lines;
    }

    internal InsightReliability ToRequest()
    {
        if (!settings.Enabled)
            return new();

        var lines = ParsePriorities();
        if (AutoReminders && (!ReminderSources || (GrantingReminders && !ActionsAvailable)))
            throw new ArgumentException("Review the requirements for reminders under Standing permissions.");

        return saved with
        {
            Priorities = lines,
            Reserve = Whole(Reserve, 0, Math.Min(10, (int)settings.DailyLimit), "reserved interruptions"),
            BypassCooldown = BypassCooldown,
            AllowBusy = AllowBusy,
            CriticalQuiet = CriticalQuiet,
            CriticalCategories = Checked(Categories),
            CriticalSources = Checked(Sources),
            AlertProjects = Checked(Projects),
            AutoReminders = AutoReminders,
            LeadMinutes = Whole(LeadMinutes, 0, 1440, "reminder lead time"),
            RetryLimit = Whole(RetryLimit, 0, 3, "follow-ups"),
            RetryMinutes = HasRetries ? Whole(RetryMinutes, 5, 120, "minutes between follow-ups") : 0,
            Planning = Planning,
            PredictiveAlerts = SupportsPredictiveAlerts ? Planning && PredictiveAlerts : null,
            EffortMinutes = Whole(EffortMinutes, 1, 480, "planning time"),
            TravelMinutes = Whole(TravelMinutes, 0, 240, "travel time"),
            DiscoverDependencies = CanDiscover && DiscoverDependencies,
            LearnOutcomes = CanLearn && LearnOutcomes,
            LearnBehavior = SupportsBehavior ? CanLearn && LearnBehavior : null
        };
    }
}
