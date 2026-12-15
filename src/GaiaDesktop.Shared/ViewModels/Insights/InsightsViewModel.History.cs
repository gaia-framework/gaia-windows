using System.Net;
using Gaia.Sdk.Core;
using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed partial class InsightsViewModel
{
    public Task ShowChecksAsync(Func<InsightDiagnostics, Task> show, CancellationToken token) =>
        RunAsync(async () =>
        {
            try
            {
                var checks = await client.DiagnosticsAsync(token);
                Check(token);
                await show(checks);
            }
            catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.NotFound)
            {
                Message = "This server does not provide detailed check status.";
            }
        }, token);

    public Task ReviewEarlierAsync(Func<InsightHistoryPreview, Task<IReadOnlyList<string>>> choose, CancellationToken token) =>
        RunAsync(async () =>
        {
            if (!CanImport || preferences is not { Enabled: true, Paused: false } saved)
                return;

            var scope = Scope;
            try
            {
                var preview = await client.PreviewHistoryAsync(saved.Revision, scope, token);
                Check(token);
                if (preview.Items.Count == 0)
                {
                    Message = "No eligible earlier commitments for this view.";
                    return;
                }

                var selected = await choose(preview);
                Check(token);
                if (selected.Count == 0)
                    return;

                var ids = preview.Items.Select(item => item.Id).Intersect(selected).ToList();
                if (ids.Count != selected.Count || ids.Count > 50 || preview.ExpiresAt <= Now || scope != Scope)
                {
                    Message = "Review the current list again before adding commitments.";
                    return;
                }

                var count = await client.ImportHistoryAsync(saved.Revision, scope, preview.PreviewId, ids, token);
                Check(token);
                await ReloadAsync(token);
                Message = count == 1 ? "One earlier commitment selected for the inbox."
                    : $"{count} earlier commitments selected for the inbox.";
            }
            catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.NotFound)
            {
                Message = "This server or view does not support reviewing earlier commitments.";
            }
        }, token);
}
