using System.Collections.ObjectModel;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts;
using Gaia.Sdk.Contracts.Dto.Subagents;
using Gaia.Sdk.Core;
using Gaia.Sdk.Subagents;
using GaiaDesktop.Shared.Services.Assistants;

namespace GaiaDesktop.Shared.ViewModels.Subagents;

public sealed record TeamLibraryItem(TeamPreset Preset, string Details);

public sealed partial class AgentTeamSettingsViewModel : ObservableObject
{
    private static readonly TeamPreset Automatic = new("", "Choose roles for each task", [], 0);
    private IAgentTeamsClient? client;
    private string? savedId;
    private bool chatScoped;
    private string? chatProject;
    private IReadOnlyList<TeamPreset> availablePresets = [];
    private bool loading;
    private TeamPreset selected = Automatic;
    private bool useTeam;
    private string? operation;
    private string? operationKey;
    private int roleLimit = 64;
    private IReadOnlyList<TeamAssistantOption> options = [TeamAssistantOption.Default];

    public event Action? Changed;

    [ObservableProperty]
    public partial bool Available { get; private set; }

    [ObservableProperty]
    public partial string Notice { get; private set; } = "";

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial bool ConfirmDelete { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChoosingTeam))]
    public partial bool Editing { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveLabel))]
    public partial bool EditingExisting { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial bool Saving { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SavedTeams), nameof(EmptyLibrary))]
    public partial IReadOnlyList<TeamPreset> Presets { get; private set; } = [Automatic];

    public ObservableCollection<TeamRoleEditor> Roles { get; } = [];

    public bool CanEdit => !Saving;

    public bool EmptyLibrary => !Presets.Any(IsSaved);

    public IReadOnlyList<TeamLibraryItem> SavedTeams => Presets.Where(IsSaved)
        .OrderBy(team => team.Name, StringComparer.CurrentCultureIgnoreCase)
        .Select(team => new TeamLibraryItem(team, TeamDetails(team))).ToArray();

    private static bool IsSaved(TeamPreset team) => team.Id.Length > 0 && team.Revision > 0;

    private string TeamDetails(TeamPreset team)
    {
        var tasks = team.Tasks?.Count ?? 0;
        var roles = team.Roles.Count;
        List<string> details = [$"{roles} {(roles == 1 ? "role" : "roles")}"];
        if (Coordination)
        {
            details.Add(tasks switch { 0 => "Plan in chat", 1 => "1 task", _ => $"{tasks} tasks" });
            details.Add(TeamStrategy.From(team.Strategy).Name);
        }
        if (team.ProjectId != null)
        {
            details.Add(Projects.FirstOrDefault(item => item.Id == team.ProjectId)?.Name ?? "Project team");
            if (team.ShareKnowledge == true) details.Add("Reuses findings");
        }
        if (team.Roles.Any(role => role.FallbackModels is { Count: > 0 })) details.Add("Fallbacks configured");
        details.Add($"Revision {team.Revision}");
        return string.Join("  ·  ", details);
    }

    public bool ChoosingTeam => !Editing;

    public bool UseTeam
    {
        get => useTeam;
        set
        {
            if (SetProperty(ref useTeam, value) && !loading) Changed?.Invoke();
        }
    }

    public TeamPreset Selected
    {
        get => selected;
        set
        {
            if (value == null || !SetProperty(ref selected, value)) return;
            ResetEditor();
            OnPropertyChanged(nameof(HasPreset));
            OnPropertyChanged(nameof(SaveLabel));
            OnPropertyChanged(nameof(PresetSummary));
            if (loading) return;
            Notice = "";
            savedId = value.Id.Length == 0 ? null : value.Id;
            Changed?.Invoke();
        }
    }

    public bool HasPreset => IsSaved(Selected);

    public string SaveLabel => EditingExisting ? "Save changes" : "Create team";

    public string PresetSummary
    {
        get
        {
            if (HasPreset)
                return (Coordination ? $"{TeamStrategy.From(Selected.Strategy).Name} · {Selected.Tasks?.Count ?? 0} saved tasks · Revision {Selected.Revision}\n" : "")
                    + (Selected.ShareKnowledge == true ? "Shares successful findings in this project.\n" : "")
                    + string.Join(Environment.NewLine, Selected.Roles.Select(role =>
                    $"{role.Name} · {options.FirstOrDefault(option => option.Id == role.AssistantId)?.Label ?? "Saved assistant unavailable"}"));

            if (Selected.Id.Length > 0)
                return "Choose another team or let the lead choose roles.";

            return "The lead can choose the roles this task needs.";
        }
    }

    public DelegationSettings Build(bool enabled) =>
        enabled && UseTeam ? new(true) { Mode = "team", TeamId = savedId } : new(enabled);

    public void RestoreForChat(DelegationSettings? settings, string? projectId)
    {
        chatScoped = true;
        chatProject = projectId;
        Projects.Clear();
        Projects.Add(TeamProjectOption.Personal);
        if (!string.IsNullOrWhiteSpace(projectId)) Projects.Add(new(projectId, "This project"));
        Project = TeamProjectOption.Personal;
        Restore(settings);
    }

    public void Restore(DelegationSettings? settings)
    {
        loading = true;
        UseTeam = settings?.Mode == "team";
        savedId = settings?.TeamId;
        // The inherited Assistant can finish loading after capability discovery.
        if (Available) ApplyPresets(availablePresets);
        else Selected = Automatic;
        loading = false;
    }

    private void ApplyPresets(IReadOnlyList<TeamPreset> presets)
    {
        availablePresets = presets;
        if (chatScoped)
            presets = presets.Where(item => item.ProjectId == null || item.ProjectId == chatProject).ToArray();
        Presets = savedId != null && presets.All(item => item.Id != savedId)
            ? [Automatic, .. presets, new(savedId, "Saved team unavailable", [], 0)]
            : [Automatic, .. presets];
        Selected = Presets.FirstOrDefault(item => item.Id == savedId) ?? Automatic;
        // Replacing ItemsSource resets WinUI's selection even when the same automatic item is retained.
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(PresetSummary));
        if (savedId != null && !HasPreset)
            Notice = "The saved team is unavailable. Choose another team or turn off team mode.";
    }

    public async Task LoadAsync(IAgentTeamsClient source, CancellationToken token, IAssistantService? assistants = null)
    {
        client = source;
        try
        {
            var capabilities = await source.GetCapabilitiesAsync(token);
            token.ThrowIfCancellationRequested();
            if (capabilities?.Enabled != true)
            {
                Available = false;
                if (UseTeam) Notice = "Teams are unavailable. Your saved setting will be preserved.";
                return;
            }
            if (assistants != null)
            {
                try
                {
                    options = TeamAssistantOption.From(await assistants.GetAssistantsAsync().WaitAsync(token));
                }
                catch (Exception) when (!token.IsCancellationRequested)
                {
                    Notice = "Couldn’t load saved assistants. Existing role choices are preserved.";
                }
            }
            token.ThrowIfCancellationRequested();
            loading = true;
            Coordination = capabilities.CoordinationVersion >= 1;
            SupportsCoordinationV2 = capabilities.CoordinationVersion >= 2;
            limits = capabilities.Limits;
            messaging = capabilities.Messaging;
            roleLimit = Math.Min(64, capabilities.Limits?.MaxTasks ?? 64);
            ApplyPresets(capabilities.Presets);
            Available = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The caller cancelled the settings refresh.
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            Available = false;
            if (UseTeam) Notice = "Couldn’t check team availability. Your saved setting will be preserved.";
        }
        finally
        {
            loading = false;
        }
    }

    [RelayCommand]
    private void NewPreset()
    {
        ResetEditor();
        Notice = "";
        Name = "";
        AddRole();
        Editing = true;
    }

    [RelayCommand]
    private void EditPreset()
    {
        if (!HasPreset) return;
        Notice = "";
        ResetEditor();
        foreach (var role in Selected.Roles) Roles.Add(new(options, role, SupportsCoordinationV2));
        SetTemplate(Selected);
        EditingExisting = true;
        Editing = true;
    }

    [RelayCommand]
    private void ResetEditor()
    {
        Name = HasPreset ? Selected.Name : "";
        SetTemplate(null);
        Roles.Clear();
        EditingExisting = false;
        Editing = false;
        ConfirmDelete = false;
    }

    [RelayCommand]
    private void AddRole()
    {
        if (Roles.Count >= roleLimit)
        {
            Notice = $"This server allows up to {roleLimit} roles.";
            return;
        }
        Roles.Add(new(options, supportsFallbacks: SupportsCoordinationV2));
    }

    [RelayCommand]
    private void RemoveRole(TeamRoleEditor role)
    {
        if (TemplateTasks.FirstOrDefault(task => task.Role == role) is { } task)
        {
            Notice = $"Choose a different role for {task.Label} before removing this role.";
            return;
        }
        Roles.Remove(role);
        Notice = "";
    }

    [RelayCommand]
    private Task SaveAsync(CancellationToken token) => ApplyAsync(false, token);

    [RelayCommand]
    private Task DeleteAsync(CancellationToken token) => ApplyAsync(true, token);

    private TeamRole[] ReadRoles()
    {
        if (string.IsNullOrWhiteSpace(Name)) throw new FormatException("Enter a team name.");
        if (Roles.Count < 1 || Roles.Count > roleLimit)
            throw new FormatException($"Choose between 1 and {roleLimit} roles.");
        var roles = Roles.Select((role, index) => role.Build(index)).ToArray();
        if (roles.Select(role => role.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != roles.Length)
            throw new FormatException("Give each role a different name or set distinct role keys.");
        return roles;
    }

    private async Task ApplyAsync(bool delete, CancellationToken token)
    {
        if (!Available || client == null || Saving || !Editing || (delete && (!ConfirmDelete || !EditingExisting))) return;
        var previous = EditingExisting ? Selected : Automatic;
        Saving = true;
        try
        {
            var template = delete ? previous : Template(previous, ReadRoles());
            EnsureOperationKey(delete, template);

            if (delete)
            {
                await client.DeletePresetAsync(previous.Id, previous.Revision, operationKey!, token);
                savedId = null;
            }
            else
            {
                TeamPreset result;
                if (previous.Id.Length > 0)
                    result = await client.UpdatePresetAsync(template, operationKey!, token);
                else if (Coordination)
                    result = await client.CreateTemplateAsync(template, operationKey!, token);
                else
                    result = await client.CreatePresetAsync(template.Name, template.Roles, operationKey!, token);
                savedId = result.Id;
            }

            operation = null;
            ResetEditor();
            Changed?.Invoke();
            Notice = delete ? "Team deleted." : "Team saved.";
            await LoadAsync(client, token);
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.Conflict)
        {
            await LoadAsync(client, token);
            Notice = "This team changed. Review its current roles before saving again.";
        }
        catch (Exception error)
        {
            Notice = error.Message;
        }
        finally
        {
            Saving = false;
        }
    }

    private void EnsureOperationKey(bool delete, TeamPreset template)
    {
        var signature = System.Text.Json.JsonSerializer.Serialize(new { delete, template });
        if (operation != signature)
        {
            operation = signature;
            operationKey = Guid.NewGuid().ToString();
        }
    }
}
