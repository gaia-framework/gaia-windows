using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Subagents;
using Gaia.Sdk.Projects;

namespace GaiaDesktop.Shared.ViewModels.Subagents;

public sealed partial class AgentTeamSettingsViewModel
{
    private TeamLimits? limits;
    private bool messaging;
    private bool projectsLoaded;
    private bool loadingProjects;

    [ObservableProperty]
    public partial bool Coordination { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShareKnowledge))]
    public partial bool SupportsCoordinationV2 { get; private set; }

    [ObservableProperty]
    public partial bool ShareKnowledge { get; set; }

    public bool CanShareKnowledge => SupportsCoordinationV2 && !string.IsNullOrWhiteSpace(Project?.Id);

    [ObservableProperty]
    public partial bool StrictRoles { get; set; }

    [ObservableProperty]
    public partial string Objective { get; set; } = "";

    [ObservableProperty]
    public partial TeamStrategy? Strategy { get; set; } = TeamStrategy.Choices[0];

    public IReadOnlyList<TeamStrategy> Strategies { get; } = TeamStrategy.Choices;

    public ObservableCollection<TeamTemplateTaskEditor> TemplateTasks { get; } = [];

    public ObservableCollection<TeamProjectOption> Projects { get; } = [TeamProjectOption.Personal];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShareKnowledge))]
    public partial TeamProjectOption? Project { get; set; } = TeamProjectOption.Personal;

    partial void OnProjectChanged(TeamProjectOption? oldValue, TeamProjectOption? newValue)
    {
        // Consent belongs to a specific project. It must never follow a scope change.
        if (oldValue?.Id != newValue?.Id) ShareKnowledge = false;
    }

    public async Task LoadProjectsAsync(ProjectsClient projects, CancellationToken token)
    {
        if (chatScoped || projectsLoaded || loadingProjects || !Coordination) return;
        loadingProjects = true;
        try
        {
            var available = await projects.ListAsync(token);
            token.ThrowIfCancellationRequested();
            var scopedProject = Project?.Id;
            var consent = ShareKnowledge;
            foreach (var item in available)
            {
                var option = new TeamProjectOption(item.Id, item.Name);
                var previous = Projects.FirstOrDefault(entry => entry.Id == item.Id);
                if (previous == null)
                {
                    Projects.Add(option);
                    continue;
                }

                // Replacing a bound item can clear ComboBox.SelectedItem.
                var selectedProject = Project?.Id == item.Id;
                Projects[Projects.IndexOf(previous)] = option;
                if (selectedProject) Project = option;
            }
            if (scopedProject == Project?.Id && CanShareKnowledge) ShareKnowledge = consent;
            projectsLoaded = true;
            OnPropertyChanged(nameof(SavedTeams));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A superseded project list must not replace the current choices.
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested) Notice = "Couldn’t load projects. Existing project selections will be preserved.";
        }
        finally
        {
            loadingProjects = false;
        }
    }

    private void SetTemplate(TeamPreset? preset)
    {
        Strategy = TeamStrategy.From(preset?.Strategy);
        Objective = preset?.Objective ?? "";
        StrictRoles = preset?.StrictRoles == true;
        if (preset?.ProjectId != null && Projects.All(item => item.Id != preset.ProjectId))
            Projects.Add(new(preset.ProjectId, "Existing project"));
        Project = Projects.First(item => item.Id == preset?.ProjectId);
        ShareKnowledge = CanShareKnowledge && preset?.ShareKnowledge == true;
        TemplateTasks.Clear();
        foreach (var task in preset?.Tasks ?? [])
            TemplateTasks.Add(new(Roles, messaging, task, SupportsCoordinationV2));
        foreach (var task in TemplateTasks) task.UpdateDependencies(TemplateTasks, true);
    }

    [RelayCommand]
    private void AddTemplateTask()
    {
        if (!Coordination || TemplateTasks.Count >= roleLimit)
        {
            Notice = $"This server allows up to {roleLimit} tasks.";
            return;
        }

        TemplateTasks.Add(new(Roles, messaging, sharedReads: SupportsCoordinationV2));
        foreach (var task in TemplateTasks) task.UpdateDependencies(TemplateTasks);
    }

    [RelayCommand]
    private void RemoveTemplateTask(TeamTemplateTaskEditor task)
    {
        if (TemplateTasks.FirstOrDefault(item => item.Dependencies.Any(link => link.Task == task && link.Selected)) is { } dependent)
        {
            Notice = $"Remove {task.Label} from the prerequisites for {dependent.Label} first.";
            return;
        }
        Notice = "";
        TemplateTasks.Remove(task);
        foreach (var other in TemplateTasks) other.UpdateDependencies(TemplateTasks);
    }

    private TeamPreset Template(TeamPreset previous, TeamRole[] roles)
    {
        var next = previous with { Name = Name.Trim(), Roles = roles };
        if (!Coordination) return next;
        if (Project == null || Strategy == null) throw new FormatException("Select a strategy and a project scope.");
        if (TemplateTasks.Count > 0 && string.IsNullOrWhiteSpace(Objective))
            throw new FormatException("Enter the objective for your saved tasks.");

        var tasks = TemplateTasks.Select(item => item.Build(roles, limits)).ToArray();
        ValidateGraph(tasks);
        return next with
        {
            Strategy = Strategy.Key,
            StrictRoles = StrictRoles,
            Tasks = tasks.Length == 0 ? null : tasks,
            Objective = string.IsNullOrWhiteSpace(Objective) ? null : Objective.Trim(),
            ShareKnowledge = CanShareKnowledge && ShareKnowledge ? true : null,
            ProjectId = Project.Id
        };
    }

    private void ValidateGraph(TeamTaskSpec[] tasks)
    {
        if (tasks.Select(task => task.Key).Distinct(StringComparer.Ordinal).Count() != tasks.Length)
            throw new FormatException("Give each task a unique key.");
        if (tasks.Sum(task => task.DependsOn.Count) > limits?.MaxDependencies)
            throw new FormatException($"This server allows up to {limits.MaxDependencies} dependencies.");
        var pendingTasks = tasks.ToDictionary(task => task.Key, StringComparer.Ordinal);
        while (pendingTasks.Count > 0)
        {
            var ready = pendingTasks.Values.FirstOrDefault(task => !task.DependsOn.Any(pendingTasks.ContainsKey));
            if (ready == null) throw new FormatException("Dependencies form a cycle. Remove a prerequisite to continue.");
            pendingTasks.Remove(ready.Key);
        }
    }
}
