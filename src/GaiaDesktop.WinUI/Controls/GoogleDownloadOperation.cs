using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Gaia.Sdk.Contracts.Models.Integrations;

namespace GaiaDesktop.WinUI.Controls;

internal sealed class GoogleDownloadOperation(string downloadId, string provider = "google") : IDisposable
{
    private readonly CancellationTokenSource _cancellation = new(TimeSpan.FromMinutes(2));

    public CancellationToken Token => _cancellation.Token;

    public void CancelIfMissing(IReadOnlyList<GoogleDownloadLink> links)
    {
        if (!links.Any(link => link.Id == downloadId && link.Provider == provider))
            Cancel();
    }

    public void Cancel() => _cancellation.Cancel();

    public void Dispose() => _cancellation.Dispose();
}
