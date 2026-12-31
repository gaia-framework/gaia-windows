using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Activity;
using Gaia.Sdk.Assistants;
using Gaia.Sdk.Core;
using Gaia.Sdk.Insights;
using Gaia.Sdk.Projects;
using GaiaDesktop.Shared.Models.Notifications;
using GaiaDesktop.Shared.Services.Notifications;

namespace GaiaDesktop.Shared.ViewModels.Insights;

public enum InsightTab { Inbox, CatchUp, Briefing, History, Quiet, Continuity, Settings }

/// <summary>Transient, account-bound workspace. Nothing is persisted on the device.</summary>
public sealed partial class InsightsViewModel(
    InsightsClient client,
    IGaiaEndpointProvider endpoint,
    IGaiaTokenProvider tokenProvider,
    ProjectsClient? projects = null,
    IAssistantsClient? assistants = null,
    INotificationService? notifications = null,
    TimeProvider? clock = null,
    ActivityClient? activity = null) : ObservableObject
{
    private readonly IGaiaAuthorizationNotifications? authorization = tokenProvider as IGaiaAuthorizationNotifications;
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private readonly long? generation = (tokenProvider as IGaiaAuthorizationNotifications)?.AuthorizationGeneration;
    private readonly string server = endpoint.ApiBaseUrl;
    private string? cursor;
    private InsightStatus? status;
    private InsightPreferences? preferences;
    private DateTimeOffset checkedAt;
    private bool initialized;
    private int contentVersion;
    private int activeVersion;

    public event Action? AuthorizationChanged
    {
        add
        {
            if (authorization != null)
                authorization.AuthorizationChanged += value;
        }
        remove
        {
            if (authorization != null)
                authorization.AuthorizationChanged -= value;
        }
    }

    public bool Current => server == endpoint.ApiBaseUrl && generation == authorization?.AuthorizationGeneration;

    public event Action<InsightChange>? InsightsChanged
    {
        add
        {
            if (notifications is IInsightUpdates events)
                events.InsightsChanged += value;
        }
        remove
        {
            if (notifications is IInsightUpdates events)
                events.InsightsChanged -= value;
        }
    }

    public InsightScope Scope { get; private set; } = new();

    public InsightTab Tab { get; private set; }

    public DateTimeOffset Now => status == null ? time.GetUtcNow() : status.ServerTime + (time.GetUtcNow() - checkedAt);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    public partial bool Busy { get; private set; }

    public bool CanInteract => !Busy && Current;

    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    [ObservableProperty]
    public partial string Health { get; private set; } = "";

    [ObservableProperty]
    public partial string DeliverySummary { get; private set; } = "";

    [ObservableProperty]
    public partial string EmptyMessage { get; private set; } = "";

    [ObservableProperty]
    public partial bool ShowSetup { get; private set; }

    [ObservableProperty]
    public partial bool CanRefresh { get; private set; }

    [ObservableProperty]
    public partial bool HasMore { get; private set; }

    [ObservableProperty]
    public partial bool CanImport { get; private set; }

    [ObservableProperty]
    public partial bool CanRevokeAll { get; private set; }

    [ObservableProperty]
    public partial bool ShowActions { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<InsightFilter> Projects { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<InsightFilter> Assistants { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<InsightRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial InsightRow? Selected { get; private set; }

    [ObservableProperty]
    public partial InsightSettings? Settings { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReceipt))]
    [NotifyPropertyChangedFor(nameof(HasRunChat))]
    public partial InsightReceipt? Receipt { get; private set; }

    public bool HasRunChat => !string.IsNullOrWhiteSpace(Receipt?.ConversationId);

    public bool HasReceipt => Receipt != null;

    public Task LoadAsync(InsightTab tab, InsightScope scope, CancellationToken token, string? target = null,
        bool fromAlert = false) =>
        RunAsync(async () =>
        {
            if (Tab != tab || Scope != scope)
                ResetContent();

            Tab = tab;
            Scope = scope;
            await ReloadAsync(token, target ?? Selected?.Data.Id,
                fromAlert: fromAlert && target != null && tab == InsightTab.Inbox && scope == new InsightScope());
        }, token);

    public Task LoadMoreAsync(CancellationToken token) =>
        RunAsync(() => HasMore ? ReadListAsync(token, cursor) : Task.CompletedTask, token);

    public Task SelectAsync(string id, CancellationToken token) =>
        RunAsync(() => ReadItemAsync(id, token), token);

    public void CloseDetail()
    {
        Selected = null;
        Receipt = null;
        ShowActions = false;
    }

    public void Invalidate()
    {
        ClearPrivateContent();
        CanReview = false;
        Message = "Your session changed. Reopen Insights.";
        OnPropertyChanged(nameof(CanInteract));
    }

    private async Task ReloadAsync(CancellationToken token, string? target = null, bool fromAlert = false)
    {
        var service = await client.GetStatusAsync(token);
        Check(token);
        target = ApplyServerCapabilities(service, target);

        if (!service.Available && Tab != InsightTab.Quiet)
        {
            ResetContent();
            Projects = [];
            Assistants = [];
            initialized = false;
            Health = "The server administrator has disabled Insights.";
            if (Tab == InsightTab.Settings)
            {
                var existing = await client.GetPreferencesAsync(token);
                Check(token);
                preferences = existing;
                CanRevokeAll = true;
            }
            return;
        }

        var saved = await client.GetPreferencesAsync(token);
        Check(token);
        if (preferences?.Revision != saved.Revision)
            initialized = false;

        preferences = saved;
        if (saved.Shadow == true && !service.Shadow)
            status = service = service with { Shadow = true };
        CanUseContinuity = CanUseContinuity && saved.Enabled && !saved.Paused && !service.Shadow;
        if (!CanUseContinuity && Tab == InsightTab.Continuity)
        {
            ResetContent();
            Tab = InsightTab.Inbox;
            target = null;
        }
        Health = service.Available ? DescribeHealth(service, saved) : "The server administrator has disabled Insights.";

        if (Tab == InsightTab.Settings)
        {
            await LoadSettingsAsync(service, saved, token);
            return;
        }

        if (Tab != InsightTab.Quiet && (service.Shadow || !saved.Enabled || saved.Paused))
        {
            ShowInactiveState(service, saved);
            return;
        }

        await LoadDestinationAsync(service, saved, target, fromAlert, token);
    }

    private void ShowInactiveState(InsightStatus service, InsightPreferences saved)
    {
        ResetContent();
        Projects = [];
        Assistants = [];
        initialized = false;
        ShowSetup = Tab == InsightTab.Inbox && !saved.Enabled && !service.Shadow;
        if (!ShowSetup)
            EmptyMessage = InactiveText(service, saved);
    }

    private async Task LoadDestinationAsync(InsightStatus service, InsightPreferences saved, string? target,
        bool fromAlert, CancellationToken token)
    {
        await LoadFiltersAsync(saved, token);
        if (!HasDestination())
        {
            ResetContent();
            EmptyMessage = "This view needs permission. Choose a different view or check sources in Insight settings.";
            return;
        }

        if (Tab == InsightTab.Quiet)
        {
            await LoadQuietAsync(saved, token);
            return;
        }

        DeliverySummary = Tab == InsightTab.Inbox ? DescribeDelivery(service, saved, Scope) : "";
        CanRefresh = Tab != InsightTab.CatchUp && saved.Sources.Length > 0 && service.Running;
        CanImport = Tab == InsightTab.Inbox && saved.Sources.Any(source => source is "memory" or "learned");
        await ReadListAsync(token);

        if (target != null && (Tab != InsightTab.CatchUp || Rows.Any(row => row.Data.Id == target)))
            await ReadItemAsync(target, token, fromAlert);
        else
            CloseDetail();
    }

    private async Task LoadSettingsAsync(InsightStatus service, InsightPreferences saved, CancellationToken token)
    {
        ResetContent();
        var sources = await client.GetSourcesAsync(token);
        Check(token);
        Settings = new(saved, sources, service.ModelEnabled,
            !service.Shadow && service.NotificationsEnabled != false,
            !service.Shadow && service.VoiceEnabled != false, service.ModelRequestCeiling,
            service.NotificationCeiling, service.ServerShadow ?? (service.Shadow && saved.Shadow != true), () => Now,
            service.ActionsEnabled && service.AutomaticRemindersEnabled != false);
        await LoadAssignmentSettingsAsync(Settings, token);
        Health = "Saved status · " + Health;
    }

    private string? ApplyServerCapabilities(InsightStatus service, string? target)
    {
        status = service;
        checkedAt = time.GetUtcNow();
        CanRefresh = false;
        ShowSetup = false;
        CanReview = service.ReviewEnabled == true;
        CanUseContinuity = service is { ContinuityEnabled: true, Available: true, Shadow: false };
        if (!CanUseContinuity && Tab == InsightTab.Continuity)
        {
            ResetContent();
            Tab = InsightTab.Inbox;
            target = null;
        }
        if (!CanReview && Tab is InsightTab.CatchUp or InsightTab.Quiet)
        {
            ResetContent();
            Tab = InsightTab.Inbox;
            target = null;
            Message = "This server doesn’t support that view. Showing your inbox.";
        }

        return target;
    }

    private bool HasDestination() =>
        (!CanReview && projects == null || Projects.Any(project => project.Id == Scope.ProjectId)) &&
        (!CanReview && assistants == null || Assistants.Any(assistant => assistant.Id == Scope.AssistantId));

    private async Task LoadFiltersAsync(InsightPreferences saved, CancellationToken token)
    {
        if (initialized)
            return;

        var projectFilters = new List<InsightFilter> { new("Personal") };
        var assistantFilters = new List<InsightFilter> { new("GAIA") };
        if (CanReview)
        {
            var destinations = await client.GetDestinationsAsync(token);
            Check(token);
            foreach (var source in destinations.Where(source => saved.Sources.Contains(source.Id)).DistinctBy(source => source.Id))
            {
                if (source.Kind == "project" && source.Id.StartsWith("project:", StringComparison.Ordinal))
                    projectFilters.Add(new(source.Label, source.Id["project:".Length..]));
                else if (source.Kind == "assistant" && source.Id.StartsWith("assistant:", StringComparison.Ordinal))
                    assistantFilters.Add(new(source.Label, source.Id["assistant:".Length..]));
            }
        }
        else if (projects != null)
        {
            var available = await projects.ListAsync(token);
            Check(token);
            projectFilters.AddRange(available.Where(item => saved.Sources.Contains("project:" + item.Id))
                .Select(item => new InsightFilter(item.Name, item.Id)));
        }

        if (!CanReview && assistants != null)
        {
            var available = await assistants.GetAssistantsAsync(token);
            Check(token);
            assistantFilters.AddRange(available.Where(item => saved.Sources.Contains("assistant:" + item.Id))
                .Select(item => new InsightFilter(item.Name, item.Id)));
        }

        Projects = projectFilters;
        Assistants = assistantFilters;
        initialized = true;
    }

    private async Task ReadListAsync(CancellationToken token, string? after = null)
    {
        if (Tab == InsightTab.Continuity)
        {
            var snapshot = await client.GetContinuityAsync(Scope, token);
            Check(token);
            SetContinuity(snapshot);
            return;
        }

        if (Tab == InsightTab.CatchUp)
        {
            await LoadCatchUpAsync(token);
            return;
        }

        var page = Tab == InsightTab.Briefing
            ? await client.BriefingAsync(Scope, after, token: token)
            : await client.ListAsync(Scope, Tab == InsightTab.History, after, token: token);
        Check(token);

        var previous = after == null ? [] : Rows;
        Rows = previous.Concat(page.Items.Where(InScope).Select(item => new InsightRow(item)))
            .DistinctBy(row => row.Data.Id).ToList();
        cursor = page.NextCursor;
        HasMore = !string.IsNullOrEmpty(cursor);
        EmptyMessage = Rows.Count == 0 ? EmptyText(Tab) : "";
    }

    private async Task ReadItemAsync(string id, CancellationToken token, bool fromAlert = false)
    {
        if (Tab == InsightTab.Continuity && Continuity?.Contains(id) != true)
        {
            CloseDetail();
            return;
        }

        if (Tab is InsightTab.Quiet or InsightTab.Settings || status is not { Available: true, Shadow: false }
            || preferences is not { Enabled: true, Paused: false })
            return;

        Insight item;
        try
        {
            item = await client.GetAsync(id, token);
        }
        catch (GaiaApiException error) when (error.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            Check(token);
            Withdraw(id);
            return;
        }
        Check(token);

        // The alert may have been withdrawn after Windows verified it. Back navigation
        // must stay in its original scope even if the item has moved since then.
        if (fromAlert && !InsightPush.CanOpen(item, id, Now, preferences))
        {
            Withdraw(id);
            return;
        }

        if (fromAlert && item.ProjectId != null && Projects.Any(project => project.Id == item.ProjectId))
        {
            Scope = new(item.ProjectId);
            DeliverySummary = DescribeDelivery(status, preferences, Scope);
            await ReadListAsync(token);
        }

        if (item.Id != id || !InScope(item) || (Tab == InsightTab.Continuity && !CanOpenContinuityItem(item)))
        {
            Withdraw(id);
            return;
        }

        ShowItem(item);
    }

    private void ShowItem(Insight item)
    {
        if (Selected?.Data.Id != item.Id || Selected.Data.Revision != item.Revision || item.State != "active")
            Receipt = null;

        Selected = new(item) { LearnOutcomes = preferences?.Reliability?.LearnOutcomes == true };
        ShowActions = item.State == "active" && item.ExpiresAt > Now && status?.ActionsEnabled == true
            && preferences?.Paused == false && Receipt?.Status is not ("uncertain" or "pending");
    }

    private bool InScope(Insight item) => Scope.ProjectId == item.ProjectId && Scope.AssistantId == item.AssistantId;

    private bool CanOpenContinuityItem(Insight item) =>
        item.ExpiresAt > Now && (item.State == "active" ||
            (item.State is "resolved" or "snoozed" or "dismissed" && Continuity?.HasSituationItem(item.Id) == true));

    private void Withdraw(string id)
    {
        CloseDetail();
        if (Tab == InsightTab.CatchUp)
            ClearCheckpoint();

        Rows = Rows.Where(row => row.Data.Id != id).ToList();
        EmptyMessage = Rows.Count == 0 ? EmptyText(Tab) : "";
        Message = "This insight is no longer available in this view.";
    }

    public async Task<bool> RecheckCitationAsync(InsightCitation citation, CancellationToken token)
    {
        var authorized = false;
        await RunAsync(async () =>
        {
            if (Selected?.Data is not { } item || !InScope(item) || !item.Evidence.Contains(citation.Data))
                return;

            try
            {
                var current = await client.EvidenceAsync(item.Id, token);
                Check(token);
                authorized = item == Selected?.Data && current.Contains(citation.Data);
            }
            catch (GaiaApiException error) when (error.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                Check(token);
            }

            if (!authorized)
                Withdraw(item.Id);
        }, token);

        return authorized;
    }

    private static string InactiveText(InsightStatus service, InsightPreferences saved)
    {
        if (service.Shadow)
            return service.ServerShadow == true || saved.Shadow != true
                ? "Your server requires Preview only. The inbox, alerts and actions are unavailable."
                : "Switch off Preview only in General settings to see your inbox and use actions.";

        if (saved.Enabled && saved.Paused)
            return "Resume checks in settings to view your insights.";

        return "Choose sources and turn on Insights in settings to get started.";
    }

    private static string EmptyText(InsightTab tab) => tab switch
    {
        InsightTab.Briefing => "No current items for your briefing.",
        InsightTab.History => "No history for this view.",
        InsightTab.CatchUp => "You’re caught up. New or changed insights will appear here.",
        _ => "No current insights for this view."
    };

    private static string DescribeHealth(InsightStatus service, InsightPreferences saved)
    {
        if (service.Shadow)
            return "Preview only · Inbox, alerts and actions are off.";

        if (!saved.Enabled)
            return "Insights is off";

        if (saved.Paused)
            return "Paused · Resume in settings";

        if (saved.Sources.Length == 0)
            return "Choose sources in settings for automatic updates";

        if (!service.Running)
            return "Worker unavailable · Updates may be delayed";

        var age = service.OldestDueSeconds is > 60 ? $" · Oldest pending check {service.OldestDueSeconds / 60:N0} min" : "";
        if (InsightTimeZoneEditor.Resolve(saved.TimeZone) == null)
            return $"Checks on{age} · Unsupported time zone. Review Delivery and escalation.";

        var quiet = InsightSettings.IsQuiet(saved, service.ServerTime) ? " · Quiet hours" : "";

        return $"Checks on{age}{quiet} · Updated {service.ServerTime.ToLocalTime():t}";
    }

    private static string DescribeDelivery(InsightStatus service, InsightPreferences saved, InsightScope scope)
    {
        if (scope.AssistantId != null || (scope.ProjectId != null &&
            saved.Reliability?.AlertProjects.Contains(scope.ProjectId) != true))
            return "Updates in this view don’t trigger alerts or voice offers.";

        if (service.NotificationCeiling == 0)
            return "Your server allows inbox updates only.";

        if (saved.FocusUntil > service.ServerTime)
            return $"Alerts paused until {saved.FocusUntil.Value.ToLocalTime():g} (device time). Change this in Availability.";

        if (saved.DailyLimit == 0)
            return "Your daily limit is zero. GAIA won’t interrupt you.";

        if (saved.Level == "minimal" && saved.BriefingTime == null)
            return "Inbox only at Minimal. You can schedule a briefing in Settings under Delivery.";

        return DescribeChannels(service, saved, scope);
    }

    private static string DescribeChannels(InsightStatus service, InsightPreferences saved, InsightScope scope)
    {
        var channels = new List<string>();

        if (service.NotificationsEnabled != false)
        {
            if (saved.Toast)
                channels.Add("in-app alerts");
            if (saved.Push)
                channels.Add("push notifications");
            if (channels.Count > 0 && saved.BriefingTime is { } time)
                channels.Add($"briefing at {time} ({saved.TimeZone})");
        }

        if (scope.ProjectId == null && service.VoiceEnabled != false && saved.Voice && saved.Level != "minimal")
            channels.Add("voice offers");

        return channels.Count == 0 ? "Inbox only. Choose optional alerts and briefings in Settings."
            : $"Delivery preferences · {string.Join(" · ", channels)}";
    }

    private void ResetContent()
    {
        CloseDetail();
        DeliverySummary = "";
        ClearCheckpoint();
        Quiet = null;
        Continuity = null;
        Rows = [];
        cursor = null;
        HasMore = false;
        CanImport = false;
        CanRevokeAll = false;
        ShowSetup = false;
        Settings = null;
        EmptyMessage = "";
    }

    public void ClearPrivateContent()
    {
        contentVersion++;
        ResetContent();
        CanUseContinuity = false;
        Projects = [];
        Assistants = [];
        preferences = null;
        status = null;
        initialized = false;
        Health = "";
        CanRefresh = false;
        Message = "";
    }

    private void Check(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        if (!Current || activeVersion != contentVersion)
            throw new OperationCanceledException();
    }

    private async Task RunAsync(Func<Task> operation, CancellationToken token)
    {
        if (Busy || token.IsCancellationRequested)
            return;

        Busy = true;
        activeVersion = contentVersion;
        Message = "";
        try
        {
            Check(token);
            await operation();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || !Current)
        {
            Invalidate();
        }
        catch (OperationCanceledException) when (activeVersion != contentVersion)
        {
            // A permission or withdrawal hint invalidated this response. A fresh request is queued.
        }
        catch (GaiaApiException ex) when (ex.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed)
        {
            await RecoverConflictAsync(token);
        }
        catch (Exception ex)
        {
            ClearPrivateContent();
            Message = Failure(ex);
        }
        finally
        {
            Busy = false;
        }
    }

    private async Task RecoverConflictAsync(CancellationToken token)
    {
        var target = Selected?.Data.Id;
        ResetContent();
        try
        {
            Check(token);
            await ReloadAsync(token, target);
            Message = "Changed on another device. Review the updated version before continuing.";
        }
        catch (Exception ex)
        {
            ClearPrivateContent();
            Message = Failure(ex);
        }
    }

    private static string Failure(Exception error) => error switch
    {
        GaiaApiException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } =>
            "Access changed. Sign in or check your permissions.",
        GaiaApiException { StatusCode: HttpStatusCode.NotFound or HttpStatusCode.Gone } =>
            "This server or item no longer supports this view. Refresh to check availability.",
        GaiaApiException { StatusCode: HttpStatusCode.TooManyRequests } =>
            "Too many requests. Wait a moment before refreshing.",
        GaiaApiException { StatusCode: HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity } =>
            "This change was rejected. Check your settings and refresh.",
        HttpRequestException or OperationCanceledException => "Unable to reach GAIA. Check your connection and refresh.",
        _ => "Couldn’t load Insights. Refresh to try again."
    };
}
