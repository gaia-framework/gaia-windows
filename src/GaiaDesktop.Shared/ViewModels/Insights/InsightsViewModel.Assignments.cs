using System.Net;
using System.Text.Json;
using Gaia.Sdk.Activity;
using Gaia.Sdk.Core;
using GaiaDesktop.Shared.Services.Notifications;
using GaiaDesktop.Shared.ViewModels.Activity;

namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed partial class InsightsViewModel
{
    private ActivityScope AssignmentScope => new(Scope.ProjectId, Scope.AssistantId);

    public string AssignmentDestination => Scope switch
    {
        { ProjectId: null, AssistantId: null } => "Personal",
        _ => string.Join(" / ", Settings?.Destinations
            .Where(entry => entry.Id == "project:" + Scope.ProjectId || entry.Id == "assistant:" + Scope.AssistantId)
            .Select(entry => entry.Label) ?? []) is { Length: > 0 } label ? label : "this destination"
    };

    private async Task LoadAssignmentSettingsAsync(InsightSettings settings, CancellationToken token)
    {
        if (activity == null)
            return;

        try
        {
            var state = await activity.GetContinuityAsync(AssignmentScope, token);
            Check(token);
            settings.Assignments = AssignmentSettings.From(state, AssignmentScope);
        }
        catch (Exception error) when (error is GaiaApiException or HttpRequestException or TaskCanceledException or JsonException)
        {
            // Assignment settings are optional. Older deployments still allow editing Insights.
            Check(token);
            settings.Assignments = null;
        }
    }

    public Task SaveAssignmentSettingsAsync(AssignmentSettings reviewed, ActivityChange change, CancellationToken token) =>
        RunAsync(async () =>
        {
            if (activity == null || Settings is not { } settings || reviewed.Scope != AssignmentScope ||
                !ReferenceEquals(settings.Assignments, reviewed))
                return;

            try
            {
                var state = await activity.UpdateContinuityAsync(reviewed.Revision, change, reviewed.Scope, token);
                Check(token);
                (notifications as IActivityUpdates)?.InvalidateAssignmentAlerts();
                settings.Assignments = AssignmentSettings.From(state, reviewed.Scope);
                Message = "Assignment settings saved. Other Insights changes are still separate.";
            }
            catch (GaiaApiException error) when (error.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed)
            {
                Check(token);
                await LoadAssignmentSettingsAsync(settings, token);
                Message = "Assignment settings changed. Review them again before saving.";
            }
            catch (Exception error) when (error is GaiaApiException or HttpRequestException or TaskCanceledException or JsonException)
            {
                Check(token);
                Message = "Couldn’t verify assignment settings. Check your connection and reopen settings.";
            }
        }, token);
}
