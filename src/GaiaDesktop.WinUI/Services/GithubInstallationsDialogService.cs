using GaiaDesktop.Services.WinUI.Dialogs;
using Gaia.Sdk.Contracts.Models.Integrations;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.WinUI.Views.Dialogs;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Services
{
    public sealed class GithubInstallationsDialogService : IGithubInstallationsDialogService
    {
        private readonly IXamlRootProvider _xamlRootProvider;

        // Prevent multiple opens (enterprise-safe)
        private static readonly SemaphoreSlim _gate = new(1, 1);

        public GithubInstallationsDialogService(IXamlRootProvider xamlRootProvider)
        {
            _xamlRootProvider = xamlRootProvider;
        }

        public async Task<GithubAppInstallation?> PickInstallationAsync(
            IReadOnlyList<GithubAppInstallation> installations,
            ISet<string> linkedInstallationIds,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // If some other dialog is already showing, you can either:
            //  - wait (current behavior), or
            //  - return null immediately by using WaitAsync(0)
            await _gate.WaitAsync(cancellationToken);

            try
            {
                var dialog = new GithubInstallationsDialog(
                    installations ?? Array.Empty<GithubAppInstallation>(),
                    linkedInstallationIds ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase));

                dialog.XamlRoot = _xamlRootProvider.XamlRoot
                    ?? throw new InvalidOperationException(
                        "IXamlRootProvider.XamlRoot is not set. Set it from a Page/Window before showing dialogs.");

                await dialog.ShowAsync();
                return dialog.SelectedInstallation;
            }
            finally
            {
                _gate.Release();
            }
        }
    }
}
