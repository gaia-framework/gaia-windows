using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed partial class InsightsViewModel
{
    public Task RevokeAllAsync(CancellationToken token) =>
        RunAsync(async () =>
        {
            if (!CanRevokeAll || preferences is not { } existing)
                return;

            var revoked = RevokedPreferences(existing);
            await client.SavePreferencesAsync(existing.HasFocusUntil ? revoked with { FocusUntil = null } : revoked, token);
            Check(token);
            await ReloadAsync(token);
            Message = "Insight permissions removed.";
        }, token);

    private static InsightPreferences RevokedPreferences(InsightPreferences existing)
    {
        return existing with
        {
            Enabled = false, Sources = [], Voice = false, Toast = false, Push = false, BriefingTime = null,
            PreserveTimeZone = true,
            ClarifyDates = existing.ClarifyDates.HasValue ? false : null,
            Shadow = existing.Shadow.HasValue ? false : null,
            RespectAvailability = existing.RespectAvailability.HasValue ? false : null,
            ReflectOnFeedback = existing.ReflectOnFeedback.HasValue ? false : null,
            Reliability = existing.Reliability == null ? null : new(),
            Model = false, Investigate = false, Personalize = false, Semantic = existing.Semantic.HasValue ? false : null
        };
    }

    public Task SaveAsync(CancellationToken token) =>
        RunAsync(async () =>
        {
            if (Settings == null)
                return;

            InsightPreferences change;
            try
            {
                change = Settings.ToRequest();
            }
            catch (ArgumentException ex)
            {
                Message = ex.Message;
                return;
            }

            var latest = await client.GetStatusAsync(token);
            Check(token);
            if (PreferenceConflict(latest, change) is { } conflict)
            {
                await ReloadAsync(token);
                Message = conflict;
                return;
            }

            await client.SavePreferencesAsync(change, token);
            Check(token);
            await ReloadAsync(token);
            Message = "Insight settings saved.";

            if (notifications != null)
            {
                try
                {
                    await notifications.RefreshAsync(cancellationToken: token);
                }
                catch (Exception) when (!token.IsCancellationRequested)
                {
                    Message = "Settings saved. Notification preferences could not be refreshed.";
                }
            }
        }, token);

    private bool DeliveryUnavailable(InsightStatus latest, InsightPreferences change)
    {
        return !latest.Available || preferences == null ||
            ((latest.Shadow || latest.VoiceEnabled == false) && change.Voice && !preferences.Voice) ||
            ((latest.Shadow || latest.NotificationsEnabled == false) &&
                ((change.Toast && !preferences.Toast) || (change.Push && !preferences.Push)));
    }

    private string? PreferenceConflict(InsightStatus latest, InsightPreferences change)
    {
        var remindersUnavailable = !latest.ActionsEnabled || latest.AutomaticRemindersEnabled == false;
        if (latest.ReliabilityEnabled != status?.ReliabilityEnabled ||
            (change.Reliability?.AutoReminders == true && remindersUnavailable && preferences?.Reliability?.AutoReminders != true))
            return "Alert options changed on the server. Review your settings before saving.";

        if (latest.NotificationCeiling != status?.NotificationCeiling)
            return "The server’s daily interruption limit changed. Review Delivery before saving.";

        if (change.DailyModelLimit.HasValue && latest.ModelRequestCeiling != status?.ModelRequestCeiling)
            return "The server’s model limit changed. Review Background activity before saving.";

        if (DeliveryUnavailable(latest, change))
            return "Delivery availability changed. Review your settings before saving.";

        return null;
    }

    public Task RequestCheckAsync(CancellationToken token) =>
        RunAsync(async () =>
        {
            if (!CanRefresh)
                return;

            var queued = await client.RefreshAsync(Scope, token);
            Check(token);
            Message = queued > 0 ? "Check requested. This view updates automatically."
                : "No new checks were queued. Existing limits still apply.";
        }, token);

    public Task ClearHistoryAsync(CancellationToken token) =>
        RunAsync(async () =>
        {
            var cleared = await client.ClearHistoryAsync(token);
            Check(token);
            ResetContent();
            await ReloadAsync(token);
            Message = $"Cleared history. Items removed: {cleared}.";
        }, token);

    public Task RespondAsync(InsightRow row, string action, CancellationToken token) =>
        RunAsync(async () =>
        {
            var item = row.Data;
            if (!ReferenceEquals(Selected, row) || !InScope(item) || !row.CanRespond(action) || item.ExpiresAt <= Now)
            {
                Message = "This insight changed. Review it before responding.";
                return;
            }

            var result = await client.RespondAsync(item.Id, item.Revision, action, token);
            Check(token);
            if (result.Id != item.Id || !InScope(result))
            {
                Withdraw(item.Id);
                return;
            }

            await ReadListAsync(token);
            await ReadItemAsync(item.Id, token);
            if (Selected != null)
                Message = action switch
                {
                    "protect" => "Always remind me is on for this commitment.",
                    "unprotect" => "Always remind me is off. Scheduled tasks stay in place.",
                    "acknowledge" => "Acknowledged. No more follow-ups for this alert.",
                    "clear_outcome" => "Feedback removed.",
                    _ => "Feedback saved."
                };
        }, token);

    public Task FeedbackAsync(string action, CancellationToken token, TimeSpan? snooze = null) =>
        RunAsync(async () =>
        {
            if (Selected?.Data is not { } item || !InScope(item))
                return;

            if (action == "snooze" && (snooze == null || Now.Add(snooze.Value) >= item.ExpiresAt))
            {
                Message = "Choose a shorter snooze. This insight expires before then.";
                return;
            }

            var result = await client.FeedbackAsync(item.Id, item.Revision, action,
                snooze == null ? null : Now.Add(snooze.Value), token);
            Check(token);
            await ReadListAsync(token);

            Receipt = null;
            if (result.Id == item.Id && InScope(result))
                await ReadItemAsync(item.Id, token);
            else
                CloseDetail();

            if (Selected == null)
                return;

            Message = FeedbackMessage(action);
        }, token);

    private static string FeedbackMessage(string action)
    {
        return action switch
        {
            "snooze" => "Snoozed. Open History to undo.",
            "resolve" or "dismiss" => "Moved to History.",
            "undo" => "Feedback undone.",
            "mute" => "Similar suggestions muted.",
            "read" => "Marked as read.",
            _ => "Feedback saved."
        };
    }

    public Task ReviewAsync(string action, Func<InsightPreview, Task<bool>> review, CancellationToken token,
        Func<InsightReminderSchedule, Task<InsightReminderChoice?>>? chooseTime = null) =>
        RunAsync(() => ReviewActionAsync(action, review, chooseTime, token), token);

    private bool IsReminderCurrent(InsightReminderChoice? choice, Insight item)
    {
        if (choice == null || Selected?.Data != item || !ShowActions)
            return false;

        if (item.ExpiresAt <= Now || choice.At <= Now || choice.At > item.ConfirmedDueAt)
        {
            Message = "This time is no longer available. Choose a new reminder time.";
            return false;
        }

        return true;
    }

    private async Task<InsightReminderChoice?> ChooseReminderAsync(Insight item,
        Func<InsightReminderSchedule, Task<InsightReminderChoice?>>? chooseTime, CancellationToken token)
    {
        if (chooseTime == null || preferences == null || InsightTimeZoneEditor.Resolve(preferences.TimeZone) is not { } zone)
        {
            Message = "Check your Insights time zone in Delivery before choosing a reminder time.";
            return null;
        }

        var schedule = new InsightReminderSchedule(item.ConfirmedDueAt, zone, () => Now);
        if (!schedule.Options.Any(option => option.Available))
        {
            Message = "The deadline has passed. Refresh to see current items.";
            return null;
        }

        var choice = await chooseTime(schedule);
        Check(token);
        return choice;
    }

    private bool IsStalePreview(Insight item, InsightPreview preview, InsightReminderChoice? choice)
    {
        return item.ExpiresAt <= Now || preview.ExpiresAt <= Now || choice?.At <= Now || Selected?.Data != item || !ShowActions;
    }

    private async Task ReviewActionAsync(string action, Func<InsightPreview, Task<bool>> review,
        Func<InsightReminderSchedule, Task<InsightReminderChoice?>>? chooseTime, CancellationToken token)
    {
        if (!ShowActions || Selected?.Data is not { } item || !item.Actions.Contains(action) || !InScope(item))
            return;

        if (item.ExpiresAt <= Now)
        {
            Message = "This insight expired. Refresh to see current items.";
            return;
        }

        InsightReminderChoice? choice = null;
        if (action == "create_reminder" && status?.TimedReminders == true)
        {
            choice = await ChooseReminderAsync(item, chooseTime, token);
            if (!IsReminderCurrent(choice, item))
                return;
        }

        InsightPreview preview;
        if (choice == null)
            preview = await client.PreviewAsync(item.Id, item.Revision, action, token);
        else
            preview = await client.PreviewReminderAsync(item.Id, item.Revision, choice.Timing,
                choice.Timing == "custom" ? choice.At : null, token);
        Check(token);
        if (preview.ExpiresAt <= Now)
        {
            Message = "The preview expired. Review the action again.";
            return;
        }

        if (!await review(preview))
            return;

        Check(token);
        if (IsStalePreview(item, preview, choice))
        {
            Message = "This preview is outdated. Review the action again.";
            return;
        }

        await DispatchAsync(item, preview, token);
    }

    private async Task DispatchAsync(Insight item, InsightPreview preview, CancellationToken token)
    {
        ShowActions = false;
        try
        {
            var result = await client.ConfirmAsync(item.Id, item.Revision, preview.Id, token);
            Check(token);
            Receipt = result;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or
            Gaia.Sdk.Core.GaiaApiException { Uncertain: true })
        {
            Check(token);
            Message = "The action outcome is unknown. Check activity before trying again.";
            Receipt = new InsightReceipt("uncertain", Message);
            return;
        }

        await ReadItemAsync(item.Id, token);
    }
}
