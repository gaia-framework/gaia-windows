using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Gaia.Sdk.Core;
using GaiaDesktop.Shared.ViewModels.Companion;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Windows.UI;

namespace GaiaDesktop.WinUI.Views.Companion;

/// <summary>Local-only presentation. The app owns all session and network state.</summary>
internal sealed class CompanionScene(Grid host)
{
    private const string Origin = "https://gaia-companion.example/index.html";
    private readonly DeferredCompanionAction open = new(callback =>
        host.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => callback()));
    private WebView2? browser;
    private Image? poster;
    private CompanionFrame? last;
    private bool failed;
    private bool retried;

    public bool Ready { get; private set; }

    // WebView2's composition bridge sits directly over the window backdrop, skipping
    // the translucent NavigationView and card. Reuse the same system fills in that order.
    public void ApplySurface(string role)
    {
        static Color Fill(string resource) => ((SolidColorBrush)Application.Current.Resources[resource]).Color;

        var fill = role switch
        {
            "Dock" => Fill("SolidBackgroundFillColorTertiaryBrush"),
            "Auxiliary" => Microsoft.UI.Colors.Transparent,
            "Text" => Fill("LayerFillColorDefaultBrush"),
            _ => Over(Fill("CardBackgroundFillColorDefaultBrush"), Fill("LayerFillColorDefaultBrush"))
        };
        host.Resources["SolidBackgroundFillColorBase"] = fill;
        CloseBrowser();
    }

    private static Color Over(Color top, Color bottom)
    {
        var remaining = bottom.A * (1 - top.A / 255d);
        var alpha = top.A + remaining;
        if (alpha == 0) return Microsoft.UI.Colors.Transparent;

        byte Channel(byte front, byte back) => (byte)Math.Round((front * top.A + back * remaining) / alpha);
        return Color.FromArgb((byte)Math.Round(alpha), Channel(top.R, bottom.R), Channel(top.G, bottom.G), Channel(top.B, bottom.B));
    }

    public void Update(CompanionFrame frame)
    {
        if (poster == null)
        {
            poster = new Image
            {
                // Keep the native fallback independent of optional Windows media
                // extensions. XAML can request the poster during viewport changes.
                Source = new BitmapImage(new Uri("ms-appx:///Companion/voice-companion/calm.png")),
                IsHitTestVisible = false
            };
            host.Children.Add(poster);
        }

        if (frame.Still)
        {
            CloseBrowser();
            return;
        }

        if (!Ready)
        {
            // WebView2 activation may pump COM messages. Never start it from
            // a XAML layout, viewport, theme or Loaded notification.
            if (browser == null && !failed && !open.Request(OpenIfVisible)) Fail();
            return;
        }

        if (frame == last) return;
        try
        {
            browser!.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(frame, GaiaJson.Options));
            last = frame;
        }
        catch (Exception)
        {
            Fail();
        }
    }

    private void OpenIfVisible()
    {
        if (failed || browser != null || poster == null || !host.IsLoaded ||
            host.Visibility != Visibility.Visible || host.XamlRoot?.IsHostVisible != true) return;
        _ = OpenAsync();
    }

    private async Task OpenAsync()
    {
        WebView2? view = null;
        try
        {
            browser = view = new WebView2
            {
                IsHitTestVisible = false,
                IsTabStop = false,
                // Let the owning XAML surface supply its theme, including the Mica backdrop.
                DefaultBackgroundColor = Microsoft.UI.Colors.Transparent,
                Opacity = 0
            };
            host.Children.Add(view);
            using var deadline = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(12));
            await view.EnsureCoreWebView2Async().AsTask().WaitAsync(deadline.Token);

            if (browser != view) return;
            var core = ConfigureBrowser(view);
            await WaitForSceneAsync(view, core, deadline);
        }
        catch (Exception)
        {
            if (browser == view) Fail();
        }
    }

    private async Task WaitForSceneAsync(WebView2 view, CoreWebView2 core, System.Threading.CancellationTokenSource deadline)
    {
        var warming = false;
        while (true)
        {
            await Task.Delay(120, deadline.Token);
            if (browser != view) return;
            // Bound the wait even if WebView2 cannot cancel the script itself.
            var status = await core.ExecuteScriptAsync("window.gaiaCompanion?.status()")
                .AsTask(System.Threading.CancellationToken.None).WaitAsync(deadline.Token);
            if (browser != view) return;
            // WebView2 has responded. Allow slow graphics to initialize once,
            // without extending the deadline on each poll.
            if (!warming && status == "\"loading\"")
            {
                warming = true;
                deadline.CancelAfter(TimeSpan.FromSeconds(30));
            }
            if (status == "\"ready\"")
            {
                Ready = true;
                view.Opacity = 1;
                poster!.Visibility = Visibility.Collapsed;
                return;
            }

            if (status == "\"still\"")
            {
                Fail(retry: false);
                return;
            }
            if (status == "\"failed\"") break;
        }
        Fail();
    }

    private CoreWebView2 ConfigureBrowser(WebView2 view)
    {
        var core = view.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreDefaultScriptDialogsEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
        core.NewWindowRequested += (_, args) => args.Handled = true;
        core.NavigationStarting += (_, args) => args.Cancel = args.Uri != Origin;
        core.DownloadStarting += (_, args) => args.Cancel = true;
        core.ProcessFailed += (_, _) =>
        {
            if (browser == view) Fail();
        };
        core.SetVirtualHostNameToFolderMapping("gaia-companion.example", Path.Combine(AppContext.BaseDirectory, "Companion"),
            CoreWebView2HostResourceAccessKind.DenyCors);
        core.Navigate(Origin);
        return core;
    }

    private void Fail(bool retry = true)
    {
        CloseBrowser();
        failed = !retry || retried;
        if (!failed)
        {
            retried = true;
            failed = !open.Request(OpenIfVisible);
        }
        System.Diagnostics.Debug.WriteLine(failed ? "Companion: still fallback" : "Companion: retrying renderer");
    }

    private void CloseBrowser()
    {
        open.Cancel();
        Ready = false;
        last = null;
        if (poster != null) poster.Visibility = Visibility.Visible;
        if (browser == null) return;

        var view = browser;
        browser = null;
        host.Children.Remove(view);
        _ = ReleaseAsync(view);
    }

    private static async Task ReleaseAsync(WebView2 view)
    {
        try
        {
            if (view.CoreWebView2 != null)
                await view.CoreWebView2.ExecuteScriptAsync("window.gaiaCompanion?.dispose()").AsTask().WaitAsync(TimeSpan.FromMilliseconds(250));
        }
        catch (Exception)
        {
            // Renderer may already have stopped.
        }
        finally
        {
            try { view.Close(); }
            catch (Exception) { /* Window already closed. */ }
        }
    }

    public void Close()
    {
        CloseBrowser();
        if (poster != null) host.Children.Remove(poster);
        poster = null;
        failed = false;
        retried = false;
    }
}
