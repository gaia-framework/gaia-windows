using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Contracts.Dto.Subagents;

namespace GaiaDesktop.Shared.ViewModels.Subagents;

public sealed record TeamStrategy(string Key, string Name, string Description)
{
    public static IReadOnlyList<TeamStrategy> Choices { get; } =
    [
        new("lead", "Lead managed", "The lead assigns tasks and reviews each result."),
        new("hybrid", "Hybrid", "Ready tasks start automatically. The lead reviews results."),
        new("automatic", "Automatic", "Ready tasks start automatically. Only deterministic checks can be automated."),
        new("supervised", "Human supervised", "You assign each task and review every result. Keep the board open or return to it later.")
    ];

    public static TeamStrategy From(string? key) => Choices.FirstOrDefault(item => item.Key == key) ?? Choices[0];
}

public sealed record TeamProjectOption(string? Id, string Name)
{
    public static TeamProjectOption Personal { get; } = new(null, "No project");
}

public sealed partial class TeamTaskRules : ObservableObject
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddFieldCommand))]
    [NotifyPropertyChangedFor(nameof(CanUseSchema))]
    public partial string ExpectedResult { get; set; } = "";

    [ObservableProperty]
    public partial string Findings { get; set; } = "";

    [ObservableProperty]
    public partial string Artifacts { get; set; } = "";

    [ObservableProperty]
    public partial string Resources { get; set; } = "";

    [ObservableProperty]
    public partial bool SupportsSharedReads { get; internal set; }

    [ObservableProperty]
    public partial string ReadResources { get; set; } = "";

    [ObservableProperty]
    public partial string AttemptLimit { get; set; } = "";

    [ObservableProperty]
    public partial bool Independent { get; set; }

    public bool CanEditLimits { get; private init; } = true;

    public static TeamTaskRules From(TeamTaskSpec task, bool attempted = false, bool sharedReads = false) => new()
    {
        CanEditLimits = !attempted,
        SupportsSharedReads = sharedReads,
        ReadResources = string.Join(", ", task.ReadResources ?? []),
        ExpectedResult = task.ExpectedResult ?? "",
        RequestLimit = task.MaxRequests?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "",
        Fields = new((task.ResultSchema?.Properties ?? new Dictionary<string, TeamResultProperty>())
            .Select(pair => new TeamResultField
            {
                Name = pair.Key,
                Type = pair.Value.Type,
                Required = task.ResultSchema!.Required.Contains(pair.Key)
            })),
        Findings = string.Join(", ", task.RequiredFindings ?? []),
        Artifacts = string.Join(", ", task.RequiredArtifacts ?? []),
        Resources = string.Join(", ", task.Resources ?? []),
        AttemptLimit = task.MaxAttempts?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "",
        Independent = task.IndependentReview == true
    };

    public TeamTaskSpec Apply(TeamTaskSpec task, TeamLimits? limits)
    {
        int? attempts = null;
        if (!string.IsNullOrWhiteSpace(AttemptLimit))
        {
            if (!int.TryParse(AttemptLimit, out var cap) || cap is < 1 or > 64 || cap > limits?.MaxAttempts)
                throw new FormatException($"Enter a positive attempt limit within the deployment limit for {task.Key}.");
            attempts = cap;
        }
        if (Independent && task.DependsOn.Count == 0)
            throw new FormatException($"Choose at least one prerequisite for independent review by {task.Key}.");

        var exclusive = Parse(Resources, 8, "exclusive resources");
        var shared = SupportsSharedReads ? Parse(ReadResources, 8, "shared resources") : null;
        if (shared != null && exclusive != null && shared.Any(exclusive.Contains))
            throw new FormatException($"Use each resource only once on {task.Key}. Exclusive access includes reading.");

        return task with
        {
            MaxRequests = ReadRequestLimit(),
            ResultSchema = ReadSchema(),
            ExpectedResult = string.IsNullOrWhiteSpace(ExpectedResult) ? null : ExpectedResult.Trim(),
            RequiredFindings = Parse(Findings, 4, "findings"),
            RequiredArtifacts = Parse(Artifacts, 4, "artifacts"),
            Resources = exclusive,
            ReadResources = shared,
            MaxAttempts = attempts,
            IndependentReview = Independent ? true : null
        };
    }

    private static string[]? Parse(string value, int max, string label)
    {
        var keys = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (keys.Length > max || keys.Distinct(StringComparer.Ordinal).Count() != keys.Length || !keys.All(TeamRoleEditor.ValidKey))
            throw new FormatException($"For {label}, use up to {max} distinct keys starting with a letter. Use letters, digits, underscores or hyphens.");
        return keys.Length == 0 ? null : keys;
    }
}

public sealed partial class TeamTaskDependency(TeamTemplateTaskEditor task) : ObservableObject
{
    public TeamTemplateTaskEditor Task { get; } = task;

    [ObservableProperty]
    public partial bool Selected { get; set; }
}

public sealed partial class TeamTemplateTaskEditor : ObservableObject
{
    private readonly TeamTaskSpec? source;

    public TeamTemplateTaskEditor(IReadOnlyList<TeamRoleEditor> roles, bool messaging, TeamTaskSpec? original = null, bool sharedReads = false)
    {
        source = original;
        Expanded = original == null;
        Roles = roles;
        Messaging = messaging;
        Rules = original == null ? new() { SupportsSharedReads = sharedReads } : TeamTaskRules.From(original, sharedReads: sharedReads);
        if (original == null)
        {
            Role = roles.Count == 0 ? null : roles[0];
            return;
        }

        Key = original.Key;
        Instructions = original.Instructions;
        Acceptance = original.Acceptance;
        AllowMessages = original.AllowMessages;
        Role = roles.FirstOrDefault(role => role.Key == original.Role);
    }

    [ObservableProperty]
    public partial bool Expanded { get; set; }

    public bool Messaging { get; }

    public TeamTaskRules Rules { get; }

    public IReadOnlyList<TeamRoleEditor> Roles { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    public partial string Key { get; set; } = "";

    public string Label => string.IsNullOrWhiteSpace(Key) ? "New task" : Key.Trim();

    [ObservableProperty]
    public partial TeamRoleEditor? Role { get; set; }

    [ObservableProperty]
    public partial string Instructions { get; set; } = "";

    [ObservableProperty]
    public partial string Acceptance { get; set; } = "";

    [ObservableProperty]
    public partial bool AllowMessages { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDependencies))]
    public partial IReadOnlyList<TeamTaskDependency> Dependencies { get; private set; } = [];

    public bool HasDependencies => Dependencies.Count > 0;

    internal void UpdateDependencies(IEnumerable<TeamTemplateTaskEditor> tasks, bool restoring = false)
    {
        Dependencies = tasks.Where(task => task != this).Select(task => new TeamTaskDependency(task)
        {
            Selected = restoring ? source?.DependsOn.Contains(task.Key) == true
                : Dependencies.Any(choice => choice.Task == task && choice.Selected)
        }).ToArray();
    }

    internal TeamTaskSpec Build(TeamRole[] roles, TeamLimits? limits)
    {
        if (!TeamRoleEditor.ValidKey(Key.Trim())) throw new FormatException("Start each task key with a letter. Use letters, digits, underscores or hyphens.");
        var role = Role == null ? -1 : Roles.ToList().IndexOf(Role);
        if (role < 0) throw new FormatException($"Select a role for {Label}.");
        if (string.IsNullOrWhiteSpace(Instructions) || string.IsNullOrWhiteSpace(Acceptance))
            throw new FormatException($"Add instructions and acceptance criteria for {Label}.");
        var dependencies = Dependencies.Where(item => item.Selected).Select(item => item.Task.Key.Trim()).ToArray();
        if (Rules.Independent && Dependencies.Any(item => item.Selected && item.Task.Role == Role))
            throw new FormatException($"Choose a different role from the prerequisites for {Label}.");
        return Rules.Apply(new(Key.Trim(), roles[role].Key, Instructions.Trim(), Acceptance.Trim(), dependencies, AllowMessages)
        {
            Extensions = source?.Extensions
        }, limits);
    }
}
