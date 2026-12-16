using System.Net;
using Gaia.Sdk.Activity;
using Gaia.Sdk.Core;

namespace GaiaDesktop.Shared.ViewModels.Activity;

public sealed partial class ActivityViewModel
{
    private sealed record Selection(ActivitySignal Signal, ActivitySelection Preview);

    private readonly Guid deviceSession = Guid.NewGuid();
    private int sequence;
    private int selectionEpoch;
    private Selection? selection;

    public ActivityDraft? Revision(Assignment reviewed)
    {
        if (!CanRevise || !CanAct || !ReferenceEquals(Selected?.Assignment, reviewed))
            return null;

        return new(reviewed.Objective, string.Join(Environment.NewLine, reviewed.Steps.Select(s => s.Label)),
            reviewed.Permission, Resolve(reviewed.ProjectId, reviewed.AssistantId), null, reviewed.GoalId,
            new AssignmentRevision(reviewed.SourceId, reviewed.Revision), DestinationLocked: true, ChangeLimit: reviewed.ChangeLimit);
    }

    public Task<ActivitySelection?> SelectPlanAsync(Assignment selected, CancellationToken token)
    {
        if (!ReferenceEquals(selected, Selected?.Assignment))
            return Task.FromResult<ActivitySelection?>(null);

        var source = new AssignmentRevision(selected.SourceId, selected.Revision);
        return PreviewAsync(Resolve(selected.ProjectId, selected.AssistantId),
            signal => client.SelectPlanAsync(signal, source, token), token);
    }

    public Task<ActivitySelection?> SelectLinkAsync(ActivityDestination destination, string link, CancellationToken token) =>
        PreviewAsync(destination, signal => client.SelectLinkAsync(signal, link, token), token);

    private async Task<ActivitySelection?> PreviewAsync(ActivityDestination destination,
        Func<ActivitySignal, Task<ActivitySelection>> request, CancellationToken token)
    {
        if (!CanClaim || !CanAct)
            return null;

        Busy = true;
        var epoch = ++selectionEpoch;
        try
        {
            Message = "";
            Check(token);
            var signal = new ActivitySignal(deviceSession, ++sequence, Now, destination.ProjectId, destination.AssistantId);
            var preview = await request(signal);
            Check(token);
            if (epoch != selectionEpoch || preview.ExpiresAt <= Now)
            {
                await DismissAsync(preview.SelectionId);
                return null;
            }

            selection = new(signal, preview);
            return preview;
        }
        catch (Exception error)
        {
            ReportSelection(error, token);
            return null;
        }
        finally
        {
            Busy = false;
        }
    }

    public async Task<ActivityReference?> ResolveAsync(ActivitySelection review, CancellationToken token)
    {
        if (!CanAct || !CanClaim || selection is not { } selected || !ReferenceEquals(review, selected.Preview))
            return null;

        selection = null;
        if (review.ExpiresAt <= Now)
        {
            Message = "The selection expired. Choose the source again.";
            return null;
        }

        Busy = true;
        var epoch = selectionEpoch;
        try
        {
            Check(token);
            var reference = await client.ResolveAsync(selected.Signal, review.SelectionId, token);
            Check(token);
            return epoch == selectionEpoch ? reference : null;
        }
        catch (Exception error)
        {
            ReportSelection(error, token);
            return null;
        }
        finally
        {
            Busy = false;
        }
    }

    public Task ClearSelectionAsync()
    {
        selectionEpoch++;
        var before = selection;
        selection = null;
        return before == null ? Task.CompletedTask : DismissAsync(before.Preview.SelectionId);
    }

    private async Task DismissAsync(Guid id)
    {
        if (!Current)
            return;

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            await client.ClearAsync(deviceSession, id, timeout.Token);
        }
        catch (Exception)
        {
            // The local selection has already been discarded. The server's one-minute expiry still applies.
        }
    }

    private void ReportSelection(Exception error, CancellationToken token)
    {
        if (token.IsCancellationRequested || !Current)
            return;

        if (error is GaiaApiException { StatusCode: HttpStatusCode.NotFound or HttpStatusCode.Conflict or HttpStatusCode.BadRequest }
            or ArgumentException)
            Message = "Selection unavailable or changed. Check your access and select the source again.";
        else
            Report(error, false);
    }
}
