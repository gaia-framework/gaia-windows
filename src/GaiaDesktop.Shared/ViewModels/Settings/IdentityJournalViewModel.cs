using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Core;
using Gaia.Sdk.Identity;
using Gaia.Sdk.Projects;

namespace GaiaDesktop.Shared.ViewModels.Settings;

public sealed record IdentityScopeOption(string? Id, string Label);

public sealed partial class IdentityJournalRow(IdentityJournalEntry entry, string scope, string identityName = "Assistant") : ObservableObject
{
    public IdentityJournalEntry Entry { get; } = entry;
    public string Scope { get; } = scope;
    public string IdentityName { get; } = identityName;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public string Content => Entry.Content;

    public string Heading => $"{char.ToUpperInvariant(Entry.Kind[0])}{Entry.Kind[1..]} · {Scope}";

    public string Attribution => Entry.Author switch
    {
        "owner" => "Edited by you",
        "shared" => "Shared from another assistant",
        _ => $"Recorded by {IdentityName}",
    };

    public string AccessibleDescription => $"{Heading}. {Content} {Metadata}";

    public string Metadata => string.Join(" · ", new[]
    {
        Entry.RecordedAt.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture),
        Attribution,
        Entry.Pinned ? "Pinned" : null,
        Entry.Retired ? "Retired" : null,
    }.Where(value => value is not null));
}

public sealed partial class IdentityJournalViewModel(IdentityClient client, ProjectsClient projects) : ObservableObject
{
    private string? _assistantId;
    private string _identityName = "Assistant";
    private string? _nextCursor;
    private string? _changesCursor;
    private bool _changesRequested;

    [ObservableProperty]
    public partial IdentitySettings? Settings { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    public partial bool IsBusy { get; private set; }

    public bool CanInteract => !IsBusy;

    [ObservableProperty]
    public partial string Status { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<IdentityScopeOption> Scopes { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<IdentityJournalRow> Entries { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<IdentityJournalRow> Profile { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<IdentityJournalRow> Revisions { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<IdentityJournalRow> Changes { get; private set; } = [];

    public bool HasMoreChanges => _changesCursor is not null;

    public bool JournalLoaded { get; private set; }
    public bool ProfileLoaded { get; private set; }
    public bool ChangesLoaded { get; private set; }
    public bool LatestReflectionLoaded { get; private set; }

    public string? ScopeId { get; set; }

    public string? ProfileProjectId { get; set; }

    public string? Kind { get; set; }

    public string? Query { get; set; }

    public string? Author { get; set; }

    public string? EntryStatus { get; set; }

    public IdentityJournalDetail? Detail { get; private set; }

    public IdentityJournalImpact? Impact { get; private set; }

    public IdentityJournalRow? LatestReflection { get; private set; }

    public Task LoadImpactAsync(string? entryId, CancellationToken ct) => ExecuteAsync(async () =>
    {
        Impact = null;
        Impact = await client.GetImpactAsync(_assistantId, entryId, ct);
    }, ct);

    public IdentityJournalRow Row(IdentityJournalEntry entry) => new(entry, entry.ProjectId is null ? "Personal" :
        Scopes.FirstOrDefault(scope => scope.Id == entry.ProjectId)?.Label ?? $"Project {entry.ProjectId}", _identityName);

    public DateTimeOffset? From { get; set; }

    public DateTimeOffset? To { get; set; }

    public bool HasMore => _nextCursor is not null;

    public Task InitializeAsync(string? assistantId, CancellationToken ct, string? identityName = null)
    {
        _assistantId = assistantId;
        _identityName = identityName ?? (assistantId is null ? "GAIA" : "Assistant");
        return ExecuteAsync(async () =>
        {
            Settings = null;
            Scopes = [];
            _changesRequested = false;
            ClearLoadedData();
            Settings = await client.GetSettingsAsync(_assistantId, ct);
            var options = new List<IdentityScopeOption> { new(null, "All locations"), new("personal", "Personal") };
            try
            {
                var available = await projects.ListAsync(ct);
                options.AddRange(available.Select(project => new IdentityScopeOption(project.Id, project.Name)));
            }
            catch (HttpRequestException)
            {
                Status = "Project names could not be loaded.";
            }
            catch (GaiaApiException)
            {
                Status = "Project names could not be loaded.";
            }

            Scopes = options;
            await ReloadAsync(ct);
        }, ct);
    }

    public bool CanSelectMode(IdentityMode mode) => Settings is { } settings && mode switch
    {
        IdentityMode.Off => true,
        IdentityMode.Use => settings.Available,
        IdentityMode.Learn => settings.Available && settings.LearningAvailable,
        _ => false,
    };

    public Task ApplyModeAsync(IdentityMode mode, CancellationToken ct) => ExecuteAsync(async () =>
    {
        if (Settings is null || !CanSelectMode(mode)) return;
        Settings = await client.SetModeAsync(_assistantId, mode, Settings.Revision, ct);
        Status = "Identity settings saved.";
    }, ct);

    public Task RefreshAsync(CancellationToken ct) => ExecuteAsync(() => ReloadAsync(ct), ct);

    public Task OlderAsync(CancellationToken ct) => ExecuteAsync(async () =>
    {
        if (_nextCursor is null) return;
        var page = await ReadPageAsync(_nextCursor, ct);
        Entries = Entries.Concat(Rows(page)).DistinctBy(row => row.Entry.Id).ToList();
        SetCursor(page.NextCursor);
    }, ct);

    public Task LoadChangesAsync(bool append, CancellationToken ct) =>
        ExecuteAsync(() => ReadChangesAsync(append, ct), ct);

    private async Task ReadChangesAsync(bool append, CancellationToken ct)
    {
        if (append && _changesCursor is null) return;
        _changesRequested = true;
        if (!append) ClearChanges();
        var page = await client.GetChangesAsync(_assistantId, ProfileProjectId, append ? _changesCursor : null, ct);
        var rows = Rows(page);
        Changes = append ? Changes.Concat(rows)
            .DistinctBy(row => (row.Entry.Id, row.Entry.Revision, row.Entry.RecordedAt, row.Entry.Retired)).ToList() : rows;
        ChangesLoaded = true;
        _changesCursor = page.NextCursor;
        OnPropertyChanged(nameof(HasMoreChanges));
    }

    public Task ShareLessonAsync(IdentityJournalEntry entry, CancellationToken ct) => ExecuteAsync(async () =>
    {
        if (_assistantId is null || entry.Kind != "lesson" || entry.Retired) return;
        await client.ShareLessonAsync(_assistantId, entry.Id, entry.Revision, ct);
        Status = "Lesson shared with your GAIA.";
    }, ct);

    public Task LoadDetailAsync(string entryId, CancellationToken ct) => ExecuteAsync(async () =>
    {
        Detail = null;
        Detail = await client.GetDetailAsync(_assistantId, entryId, ct);
    }, ct);

    public Task LoadRevisionsAsync(IdentityJournalEntry entry, CancellationToken ct) => ExecuteAsync(async () =>
    {
        Revisions = [];
        Revisions = Rows(await client.GetRevisionsAsync(_assistantId, entry.Id, ct));
    }, ct);

    public Task ChangeAsync(IdentityJournalEntry entry, IdentityJournalChange change, CancellationToken ct) => ExecuteAsync(async () =>
    {
        await client.ChangeEntryAsync(_assistantId, entry.Id, change, ct);
        await ReloadAsync(ct);
        Status = "Journal entry updated.";
    }, ct);

    public Task ForgetAsync(IdentityJournalEntry entry, CancellationToken ct) => ExecuteAsync(async () =>
    {
        await client.ForgetAsync(_assistantId, entry.Id, entry.Revision, ct);
        await ReloadAsync(ct);
        Status = "Journal entry forgotten.";
    }, ct);

    public Task ResetAsync(CancellationToken ct) => ExecuteAsync(async () =>
    {
        await client.ResetAsync(_assistantId, ct);
        ClearLoadedData();
        Settings = await client.GetSettingsAsync(_assistantId, ct);
        await ReloadAsync(ct);
        Status = "Identity journal cleared.";
    }, ct);

    public Task ReflectAsync(CancellationToken ct) => ExecuteAsync(async () =>
    {
        var result = await client.ReflectAsync(_assistantId, ProfileProjectId, ct);
        Status = result.Queued switch
        {
            0 => "No eligible experiences are waiting for reflection.",
            1 => "One experience queued for reflection.",
            _ => $"{result.Queued} experiences queued for reflection.",
        };
    }, ct);

    private async Task ReloadAsync(CancellationToken ct)
    {
        // The destination or consent may have changed. Discard the previous scope before any request can fail.
        ClearLoadedData();
        var journal = await ReadPageAsync(null, ct);
        Entries = Rows(journal);
        JournalLoaded = true;
        SetCursor(journal.NextCursor);

        Profile = Rows(await client.GetProfileAsync(_assistantId, ProfileProjectId, ct));
        ProfileLoaded = true;

        var recent = await client.ListAsync(_assistantId, kind: "reflection", projectId: ProfileProjectId ?? "personal", limit: 1, cancellationToken: ct);
        LatestReflection = Rows(recent).FirstOrDefault();
        LatestReflectionLoaded = true;
        if (_changesRequested) await ReadChangesAsync(false, ct);
    }

    private void ClearLoadedData()
    {
        Entries = [];
        Profile = [];
        Revisions = [];
        LatestReflection = null;
        Detail = null;
        Impact = null;
        JournalLoaded = false;
        ProfileLoaded = false;
        LatestReflectionLoaded = false;
        SetCursor(null);
        ClearChanges();
    }

    private void ClearChanges()
    {
        Changes = [];
        ChangesLoaded = false;
        _changesCursor = null;
        OnPropertyChanged(nameof(HasMoreChanges));
    }

    private Task<IdentityJournalPage> ReadPageAsync(string? cursor, CancellationToken ct) =>
        client.ListAsync(_assistantId, Query, Kind, ScopeId, cursor, author: Author, from: From, to: To,
            status: EntryStatus, cancellationToken: ct);

    private List<IdentityJournalRow> Rows(IdentityJournalPage page) => page.Entries.Select(Row).ToList();

    private void SetCursor(string? cursor)
    {
        _nextCursor = cursor;
        OnPropertyChanged(nameof(HasMore));
    }

    private async Task RefreshAfterConflictAsync(GaiaApiException conflict, CancellationToken ct)
    {
        Status = conflict.Message;
        ClearLoadedData();
        try
        {
            Settings = await client.GetSettingsAsync(_assistantId, ct);
            await ReloadAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The caller no longer needs the conflict refresh.
        }
        catch (Exception)
        {
            Status = "Could not refresh the latest revision. Reopen the journal to try again.";
        }
    }

    private async Task ExecuteAsync(Func<Task> operation, CancellationToken ct)
    {
        if (IsBusy || ct.IsCancellationRequested) return;
        IsBusy = true;
        Status = string.Empty;
        try
        {
            await operation();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // A cancelled journal operation does not need an error banner.
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.Conflict)
        {
            await RefreshAfterConflictAsync(error, ct);
        }
        catch (Exception)
        {
            Status = "Could not complete this request. Check your connection and reopen the journal to try again.";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
