using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class ShellPage
{
    private long? codeGeneration;

    private void CodeAccountChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        if (!_isDetached && codeGeneration != authorization?.AuthorizationGeneration)
            _ = DiscoverCodeAsync();
    });

    private async Task DiscoverCodeAsync()
    {
        codeGeneration = authorization?.AuthorizationGeneration;
        CodeItem.Visibility = Visibility.Collapsed;
        var services = App.Current.ServiceHost.Services;
        var identity = services.GetRequiredService<IGaiaTokenProvider>();
        if (string.IsNullOrEmpty(identity.GetAccessToken())) return;

        var generation = authorization?.AuthorizationGeneration;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            var access = await services.GetRequiredService<CodeSessionsClient>().DiscoverAsync(timeout.Token);
            if (!_isDetached && generation == authorization?.AuthorizationGeneration && access?.CanReview == true)
                CodeItem.Visibility = Visibility.Visible;
        }
        catch (Exception error) when (error is OperationCanceledException or InvalidOperationException or UriFormatException)
        {
            // Optional discovery must not interfere with ordinary Assistant startup.
        }
    }
}
