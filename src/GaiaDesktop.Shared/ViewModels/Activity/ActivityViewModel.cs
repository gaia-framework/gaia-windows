using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Activity;
using Gaia.Sdk.Assistants;
using Gaia.Sdk.Core;
using Gaia.Sdk.Projects;

namespace GaiaDesktop.Shared.ViewModels.Activity;

/// <summary>Each visit is bound to one server and owner. Drafts and handoffs stay in memory for this visit only.</summary>
public sealed partial class ActivityViewModel(
    ActivityClient client,
    IGaiaEndpointProvider endpoint,
    IGaiaTokenProvider tokens,
    ProjectsClient? projects = null,
    IAssistantsClient? assistants = null,
    TimeProvider? clock = null) : ObservableObject
{
    private readonly IGaiaAuthorizationNotifications? auth = tokens as IGaiaAuthorizationNotifications;
    private readonly long? generation = (tokens as IGaiaAuthorizationNotifications)?.AuthorizationGeneration;
    private readonly string server = endpoint.ApiBaseUrl;
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private readonly List<ActivityItem> items = [];
    private readonly List<ActivityDestination> destinations = [new("Personal")];
    private string? cursor;
    private DateTimeOffset? asOf;
    private DateTimeOffset fetchedAt;
    private bool loaded;

    public bool Current => server == endpoint.ApiBaseUrl && auth?.AuthorizationGeneration == generation;

    public bool CanInteract => !Busy && Current;

    public DateTimeOffset Now => asOf is { } date ? date + (time.GetUtcNow() - fetchedAt) : time.GetUtcNow();

    public ActivitySection Section { get; private set; }

    public IReadOnlyList<ActivityDestination> Destinations => destinations;

    public ActivityDestination? Filter { get; private set; }

    public DelegationCapabilities? Capabilities { get; private set; }

    public bool CanDelegate => Online && ActivityDraft.Permissions(Capabilities).Count > 0;

    public bool CanClaim => Online && Capabilities is { Enabled: true, Context: true };

    public bool CanShare => CanClaim && Selected?.Assignment != null;

    public bool CanRevise => CanDelegate && Selected?.CanRevise == true;

    public bool CanFreeze => Online && Capabilities is { Mode: "execute", PolicyRevision: >= 0 };

    public string PolicyAction => Capabilities?.Frozen == true ? "Unfreeze changes" : "Freeze changes";

    public string PolicyNote => Capabilities?.Frozen == true
        ? "Changes are frozen for this account. Monitoring continues. Manage this in More Activity options." : "";

    public IReadOnlyList<ActivityDecision> Decisions => Selected is { Assignment: { } plan } selected
        ? selected.Decisions.Where(option => Allows(plan, option.Command)).ToList() : [];

    public bool CanAct => CanInteract && Online;

    public string Checked => asOf is { } date ? $"As of {date.LocalDateTime:g}" : "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    [NotifyPropertyChangedFor(nameof(CanAct))]
    public partial bool Busy { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDelegate))]
    [NotifyPropertyChangedFor(nameof(CanFreeze))]
    [NotifyPropertyChangedFor(nameof(CanClaim))]
    [NotifyPropertyChangedFor(nameof(CanShare))]
    [NotifyPropertyChangedFor(nameof(CanRevise))]
    [NotifyPropertyChangedFor(nameof(CanAct))]
    public partial bool Online { get; private set; }

    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    [ObservableProperty]
    public partial string Health { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasMore { get; private set; }

    [ObservableProperty]
    public partial string Empty { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<ActivityRow> Rows { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShare))]
    [NotifyPropertyChangedFor(nameof(CanRevise))]
    [NotifyPropertyChangedFor(nameof(Decisions))]
    public partial ActivityRow? Selected { get; private set; }

    public Task RefreshAsync(CancellationToken token, string? assignmentId = null) =>
        RunAsync(async () =>
        {
            Capabilities = await TryCatalogAsync(() => client.CapabilitiesAsync(token), token);
            Check(token);
            if (!loaded)
                await LoadDestinationsAsync(token);

            await ReadAsync(token, assignmentId ?? Selected?.Assignment?.SourceId);
        }, token);

    public Task ChangeSectionAsync(ActivitySection section, CancellationToken token)
    {
        if (!CanInteract)
            return Task.CompletedTask;

        Section = section;
        ResetList();
        return RefreshAsync(token);
    }

    public void ChooseDestination(ActivityDestination? destination)
    {
        if (!CanInteract)
            return;

        Filter = destination;
        Selected = null;
        Display();
    }

    public Task LoadMoreAsync(CancellationToken token) =>
        cursor == null || !Online ? Task.CompletedTask : RunAsync(() => ReadAsync(token, more: true), token);

    public Task OpenAsync(ActivityRow? row, CancellationToken token)
    {
        if (!CanInteract)
            return Task.CompletedTask;

        if (row?.Item.Source != "delegation")
        {
            Selected = row;
            return Task.CompletedTask;
        }

        return RunAsync(async () =>
        {
            Selected = null;
            var detail = await client.GetAsync(row.Item.SourceId, token);
            Check(token);
            SelectAssignment(detail, row.Item.SourceId);
        }, token);
    }

    public ActivityDestination Resolve(string? projectId, string? assistantId)
    {
        var project = destinations.Find(d => projectId != null && d.ProjectId == projectId);
        var assistant = destinations.Find(d => assistantId != null && d.AssistantId == assistantId);

        if (projectId != null && assistantId != null)
            return new($"{project?.Label ?? "Project"} / {assistant?.Label ?? "Assistant"}", projectId, assistantId);

        if ((project ?? assistant) is { } known)
            return known;

        if (projectId != null)
            return new("Project", projectId);

        return assistantId != null ? new("Assistant", null, assistantId) : destinations[0];
    }

    public void Clear()
    {
        ResetList();
        Briefing = null;
        editors.Clear();
        SupportsBriefing = false;
        Filter = null;
        loaded = false;
        destinations.Clear();
        destinations.Add(new("Personal"));
        Health = "";
        Message = "";
        Online = false;
        Capabilities = null;
        Draft = null;
        Proposal = null;
        Handoff = null;
        pending = null;
        selection = null;
    }

    private async Task LoadDestinationsAsync(CancellationToken token)
    {
        if (projects != null && await TryCatalogAsync(() => projects.ListAsync(token), token) is { } list)
        {
            Check(token);
            destinations.AddRange(list.Select(p => new ActivityDestination($"Project · {p.Name}", p.Id)));
        }

        if (assistants != null && await TryCatalogAsync(() => assistants.GetAssistantsAsync(token), token) is { } available)
        {
            Check(token);
            destinations.AddRange(available.Select(a => new ActivityDestination($"Assistant · {a.Name}", null, a.Id)));
        }

        loaded = true;
    }

    private async Task<T?> TryCatalogAsync<T>(Func<Task<T>> read, CancellationToken token) where T : class
    {
        Check(token);
        try
        {
            return await read();
        }
        catch (Exception error) when (error is HttpRequestException or GaiaApiException or TaskCanceledException)
        {
            Check(token);
            return null;
        }
    }

    private async Task ReadAsync(CancellationToken token, string? assignmentId = null, bool more = false)
    {
        Check(token);
        var feed = await client.ListAsync(Section, more ? cursor : null, token: token);
        Check(token);

        if (!more)
            items.Clear();

        items.AddRange(feed.Items);
        cursor = more && feed.NextCursor == cursor ? null : feed.NextCursor;
        HasMore = !string.IsNullOrEmpty(cursor);
        asOf = feed.AsOf;
        fetchedAt = time.GetUtcNow();
        OnPropertyChanged(nameof(Checked));

        if (feed.Partial is { Count: > 0 })
            Health = $"Some sources are unavailable · {string.Join(", ", feed.Partial)}";
        else if (Capabilities == null)
            Health = "Delegation settings are unavailable.";
        else if (!Capabilities.Enabled)
            Health = "Delegation is disabled on this server.";
        else
            Health = "";
        Display();

        if (assignmentId != null)
        {
            var detail = await client.GetAsync(assignmentId, token);
            Check(token);
            SelectAssignment(detail, assignmentId);
        }
        else if (!more && Selected is { } previous)
        {
            Selected = Rows.FirstOrDefault(r => r.Item.Id == previous.Item.Id);
        }

        Online = true;
        NotifyBriefingActions();
        OnPropertyChanged(nameof(CanDelegate));
        OnPropertyChanged(nameof(CanFreeze));
        OnPropertyChanged(nameof(PolicyNote));
        OnPropertyChanged(nameof(PolicyAction));
        OnPropertyChanged(nameof(Decisions));
        OnPropertyChanged(nameof(CanClaim));
        OnPropertyChanged(nameof(CanShare));
        OnPropertyChanged(nameof(CanRevise));
    }

    private void SelectAssignment(Assignment assignment, string? expectedId = null)
    {
        if (assignment.Source != "delegation" || expectedId != null && assignment.SourceId != expectedId)
            throw new InvalidDataException();

        if (Filter != null && !Filter.Includes(assignment))
        {
            Filter = null;
            Display();
        }

        Selected = Row(assignment);
    }

    private void Display()
    {
        // Activity can change while older pages are being read. Resolve overlaps before filtering by destination.
        var rows = items.GroupBy(item => item.Id)
            .Select(group => group.OrderByDescending(item => item.Revision).ThenByDescending(item => item.UpdatedAt).First())
            .Where(item => Filter?.Includes(item) ?? true)
            .Select(Row);
        Rows = Section == ActivitySection.Now
            ? rows.GroupBy(r => r.Priority).OrderBy(g => g.Key).SelectMany(g => g
                .Select((r, index) => index == 0 ? r with { Heading = r.Group } : r)).ToList()
            : rows.ToList();

        if (Rows.Count != 0 || asOf == null)
            Empty = "";
        else if (HasMore)
            Empty = "No matches so far. Load more to check older items.";
        else if (Filter != null)
            Empty = "No matching work in this destination.";
        else if (Health.StartsWith("Some sources", StringComparison.Ordinal))
            Empty = "No items from available sources.";
        else
            Empty = Section switch
            {
                ActivitySection.History => "No previous activity yet.",
                ActivitySection.Monitoring => "No active monitors.",
                _ => "Nothing needs you right now."
            };
    }

    private ActivityRow Row(ActivityItem item) => new(item, Resolve(item.ProjectId, item.AssistantId).Label);

    private void ResetList()
    {
        items.Clear();
        Selected = null;
        Rows = [];
        HasMore = false;
        cursor = null;
        asOf = null;
        OnPropertyChanged(nameof(Checked));
        Empty = "";
    }

    private void Check(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Current)
            throw new OperationCanceledException();
    }
}
