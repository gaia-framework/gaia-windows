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

public sealed partial class AgentTeamSettingsViewModel : ObservableObject
{
    private static readonly TeamPreset Automatic = new("", "Choose roles for each task", [], 0);
    private IAgentTeamsClient? client;
    private string? savedId;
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
    public partial IReadOnlyList<TeamPreset> Presets { get; private set; } = [Automatic];

    public ObservableCollection<TeamRoleEditor> Roles { get; } = [];

    public bool CanEdit => !Saving;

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

    public bool HasPreset => Selected.Id.Length > 0 && Selected.Revision > 0;

    public string SaveLabel => EditingExisting ? "Save changes" : "Create team";

    public string PresetSummary => HasPreset
        ? string.Join(Environment.NewLine, Selected.Roles.Select(role =>
            $"{role.Name} · {options.FirstOrDefault(option => option.Id == role.AssistantId)?.Label ?? "Saved assistant unavailable"}"))
        : Selected.Id.Length > 0 ? "Choose another team or let the lead choose roles." :
            "The lead can choose the roles this task needs.";

    public DelegationSettings Build(bool enabled) =>
        enabled && UseTeam ? new(true) { Mode = "team", TeamId = savedId } : new(enabled);

    public void Restore(DelegationSettings? settings)
    {
        loading = true;
        UseTeam = settings?.Mode == "team";
        savedId = settings?.TeamId;
        // The inherited Assistant can finish loading after capability discovery.
        if (Available) ApplyPresets(Presets.Where(item => item.Revision > 0).ToArray());
        else Selected = Automatic;
        loading = false;
    }

    private void ApplyPresets(IReadOnlyList<TeamPreset> presets)
    {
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
            roleLimit = Math.Min(64, capabilities.Limits?.MaxTasks ?? 64);
            ApplyPresets(capabilities.Presets);
            Available = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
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
        Name = "";
        AddRole();
        Editing = true;
    }

    [RelayCommand]
    private void EditPreset()
    {
        if (!HasPreset) return;
        ResetEditor();
        foreach (var role in Selected.Roles) Roles.Add(new(options, role));
        EditingExisting = true;
        Editing = true;
    }

    [RelayCommand]
    private void ResetEditor()
    {
        Name = HasPreset ? Selected.Name : "";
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
        Roles.Add(new(options));
    }

    [RelayCommand]
    private void RemoveRole(TeamRoleEditor role) => Roles.Remove(role);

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
            var name = Name.Trim();
            var roles = delete ? [] : ReadRoles();
            var signature = System.Text.Json.JsonSerializer.Serialize(new { delete, previous.Id, previous.Revision, name, roles });
            if (operation != signature)
            {
                operation = signature;
                operationKey = Guid.NewGuid().ToString();
            }

            if (delete)
            {
                await client.DeletePresetAsync(previous.Id, previous.Revision, operationKey!, token);
                savedId = null;
            }
            else
            {
                var result = previous.Id.Length == 0
                    ? await client.CreatePresetAsync(name, roles, operationKey!, token)
                    : await client.UpdatePresetAsync(previous with { Name = name, Roles = roles }, operationKey!, token);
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
}
