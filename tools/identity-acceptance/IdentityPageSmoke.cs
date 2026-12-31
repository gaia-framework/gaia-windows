#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Activity;
using Gaia.Sdk.Core;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.ViewModels.Settings;
using GaiaDesktop.WinUI.Services;
using GaiaDesktop.WinUI.Views.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;

namespace GaiaDesktop.WinUI.Acceptance;

// Compiled only by the explicit opt-in build in Run.ps1.
internal sealed partial class IdentityPageSmoke : App
{
    private const string CitationName = "IdentityCitation";
    private const string DetailTextName = "DetailText";
    private const string EvidenceTabName = "EvidenceTab";
    private const string ScrollerName = "Scroller";

    [STAThread]
    public static void Main()
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(initialization =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new IdentityPageSmoke();
        });
    }

    private static string DirectoryPath => Environment.GetEnvironmentVariable("GAIA_IDENTITY_CAPTURE_DIR")
        ?? throw new InvalidOperationException("Specify a local evidence directory.");

    private static void Trace(string message) => File.AppendAllText(Path.Combine(DirectoryPath, "receipt.txt"), message + Environment.NewLine);

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            File.WriteAllText(Path.Combine(DirectoryPath, "receipt.txt"), string.Empty);
            await VerifyAsync();
            Trace("PASS");
            Environment.Exit(0);
        }
        catch (Exception error)
        {
            Trace(error.ToString());
            Environment.Exit(1);
        }
    }

    private sealed record Access(string ApiBaseUrl, string Token) : IGaiaEndpointProvider, IGaiaTokenProvider, IGaiaAuthRefreshHandler, IGaiaAuthorizationNotifications
    {
        public long AuthorizationGeneration { get; private set; } = 1;

        public event Action? AuthorizationChanged;

        public void Invalidate()
        {
            AuthorizationGeneration++;
            AuthorizationChanged?.Invoke();
        }

        public string? GetAccessToken() => Token;
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    private static async Task<Access> LoginAsync()
    {
        var path = Environment.GetEnvironmentVariable("GAIA_IDENTITY_TEST_LOGIN") ?? throw new InvalidOperationException("Supply a disposable test login.");
        var api = Environment.GetEnvironmentVariable("GAIA_IDENTITY_TEST_API") ?? "http://127.0.0.1:3001/api/v1";
        if (!new Uri(api).IsLoopback) throw new InvalidOperationException("The acceptance server must be loopback.");
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        if (TestInsights && json.RootElement.TryGetProperty("GAIA_INSIGHTS_FIXTURE_TOKEN", out var token))
        {
            Require(json.RootElement.GetProperty("GAIA_INSIGHTS_FIXTURE_API").GetString() == api,
                "The token fixture must match the requested loopback deployment.");
            return new Access(api, token.GetString() ?? throw new InvalidOperationException("Missing test token."));
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, api + "/auth/login")
        {
            Content = JsonContent.Create(new
            {
                email = json.RootElement.GetProperty("email").GetString(),
                password = json.RootElement.GetProperty("password").GetString()
            })
        };
        var origin = "http://localhost:3000";
        if (json.RootElement.TryGetProperty("web", out var web))
        {
            var url = new Uri(web.GetString() ?? string.Empty);
            Require(url.IsLoopback && url.Scheme is "http" or "https", "The test website must be loopback.");
            origin = url.GetLeftPart(UriPartial.Authority);
        }

        request.Headers.TryAddWithoutValidation("Origin", origin);
        request.Headers.TryAddWithoutValidation("x-gaia-client", "gaia-web");
        using var http = new HttpClient();
        using var response = await http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var cookie = response.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith("gaia_access=", StringComparison.Ordinal));
        return new Access(api, Uri.UnescapeDataString(cookie.Split(';')[0]["gaia_access=".Length..]));
    }

    private sealed class TestLog : Gaia.Sdk.Contracts.Services.Common.ILoggerService
    {
        public void Debug(string message)
        {
            // Keep verbose diagnostics out of the acceptance receipt.
        }
        public void Info(string message)
        {
            // The acceptance receipt records explicit checkpoints only.
        }
        public void Warn(string message)
        {
            if (RoomTest && message.StartsWith("Live RTC ", StringComparison.Ordinal))
                Trace(message);
        }
        public void Error(string message)
        {
            // Free-form error messages can contain private test data.
        }
        public void Error(Exception ex, string message) => Trace("Diagnostic: " + ex.GetType().Name);
        public void Fatal(string message)
        {
            // Free-form fatal messages can contain private test data.
        }
        public void Fatal(Exception ex, string message) => Trace("Fatal: " + ex.GetType().Name);
    }

    private sealed record LocalConfig(string ApiBaseUrl) : GaiaDesktop.Shared.Services.Common.IAppSettingsService
    {
        public string LocalAgentWebSocketUrl => "ws://127.0.0.1:1";
        public string GetSetting(string key, string defaultValue = "") => defaultValue;
    }

    private sealed class LocalTokenStore(string token) : GaiaDesktop.Shared.Services.Authentication.ITokenStorageService
    {
        private string _access = token;
        private string _refresh = "";
        public void SaveToken(string value, DateTime expiresAt) => _access = value;
        public void SaveRefreshToken(string value) => _refresh = value;
        public string GetToken() => _access;
        public string GetRefreshToken() => _refresh;
        public void DeleteToken() => _access = "";
        public void DeleteRefreshToken() => _refresh = "";
        public bool IsTokenExpired() => false;
        public bool IsCloseToExpiry() => false;
    }

    private sealed class Settings : GaiaDesktop.Shared.Services.Common.IUserSettingsService
    {
        private readonly Dictionary<string, object?> _values = new();
        public event EventHandler<string>? SettingChanged;
        public void Set<T>(string key, T value) { _values[key] = value; SettingChanged?.Invoke(this, key); }
        public T? Get<T>(string key) => _values.TryGetValue(key, out var value) && value is T typed ? typed : default;
        public T Get<T>(string key, T fallback) => _values.TryGetValue(key, out var value) && value is T typed ? typed : fallback;
        public T? GetAndDeserialize<T>(string key, Newtonsoft.Json.JsonSerializerSettings settings) => Get<T>(key);
        public void SetAndSerialize<T>(string key, T value, Newtonsoft.Json.JsonSerializerSettings settings) => Set(key, value);
    }

    private async Task VerifyAsync()
    {
        var syntheticActivation = Environment.GetEnvironmentVariable("GAIA_INSIGHTS_SMOKE_ACTIVATION") == "true";
        var context = Environment.GetEnvironmentVariable("GAIA_CONTEXT_SMOKE");
        var syntheticContext = context == "true";
        var syntheticConversation = Environment.GetEnvironmentVariable("GAIA_CONVERSATION_SMOKE") == "true";
        var access = syntheticConversation || syntheticActivation || syntheticContext ? new Access("http://127.0.0.1:1/api/v1", "synthetic") : await LoginAsync();
        var voiceModel = Environment.GetEnvironmentVariable("GAIA_VOICE_TEST_MODEL");
        ServiceHost.Dispose();
        ServiceHost = ServiceConfiguration.BuildServiceHost(services =>
        {
            services.AddSingleton<GaiaDesktop.Shared.Services.Common.IUserSettingsService>(new Settings());
            services.AddSingleton<GaiaDesktop.Shared.Services.Common.IAppSettingsService>(new LocalConfig(access.ApiBaseUrl));
            services.AddSingleton<GaiaDesktop.Shared.Services.Authentication.ITokenStorageService>(new LocalTokenStore(access.Token));
            services.AddSingleton<Gaia.Sdk.Contracts.Services.Common.ILoggerService>(new TestLog());
            services.AddSingleton<IGaiaEndpointProvider>(access);
            services.AddSingleton<IGaiaTokenProvider>(access);
            services.AddSingleton<IGaiaAuthRefreshHandler>(access);
            if (TestInsights && !string.IsNullOrWhiteSpace(voiceModel))
            {
                if (!RoomTest)
                    services.RemoveAll<GaiaDesktop.Shared.Services.Voice.IVoiceRoomAudioFactory>();

                services.AddSingleton<GaiaDesktop.Shared.Services.Audio.IAudioSessionService>(new VoiceLoopback());
            }

            if (syntheticActivation)
                ConfigureSyntheticActivation(services, access);
            if (syntheticContext)
                ConfigureContext(services, access);
            if (syntheticConversation)
                ConfigureConversations(services, access);
        });
        var navigation = ServiceHost.Services.GetRequiredService<INavigationService>();
        if (Environment.GetEnvironmentVariable("GAIA_LIVE_CONVERSATION") == "true")
        {
            await VerifyLiveConversationsAsync(navigation);
            return;
        }
        if (syntheticConversation)
        {
            await VerifyConversationsAsync(navigation);
            return;
        }
        if (syntheticContext || context == "live")
        {
            await VerifyContextAsync(navigation, access, syntheticContext);
            return;
        }
        if (syntheticActivation)
        {
            await VerifyActivationAsync(navigation, access);
            return;
        }
        if (TestInsights)
        {
            if (!string.IsNullOrWhiteSpace(voiceModel))
            {
                await VerifyVoiceModelAsync(voiceModel);
                return;
            }

            if (Environment.GetEnvironmentVariable("GAIA_INSIGHTS_SMOKE_ACTIVITY_VOICE") == "true")
            {
                await VerifyActivityVoiceAsync();
                return;
            }

            if (Environment.GetEnvironmentVariable("GAIA_INSIGHTS_SMOKE_ACTIVITY") == "true")
            {
                await VerifyActivityBriefingAsync(navigation, ServiceHost.Services.GetRequiredService<ActivityClient>());
                return;
            }

            await VerifyInsightsAsync(navigation);
            return;
        }

        var surface = (Grid)Microsoft.UI.Xaml.Markup.XamlReader.Load("""
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" RequestedTheme="Dark" Background="{ThemeResource SolidBackgroundFillColorBaseBrush}" />
            """);
        var shell = new ShellPage();
        surface.Children.Add(shell);
        var frame = Required(navigation.MainFrame as Frame);
        var window = new Window { Content = surface, Title = "GAIA local identity acceptance" };
        typeof(App).GetProperty(nameof(MainWindow))!.SetValue(null, window);

        window.AppWindow.MoveAndResize(new(-3500, 40, 1240, 850));
        window.Activate();
        await Until(() => shell.IsLoaded && frame.ActualWidth > 0);
        _ = ServiceHost.Services.GetRequiredService<MemorySettingsViewModel>();
        navigation.NavigateTo(NavigationPageKeys.AssistantsPage);
        await Until(() => frame.Content is AssistantsPage list && list.ViewModel.Assistants.Count > 0);
        async Task CompareCanvasAsync(string size, int width)
        {
            window.AppWindow.Resize(new(width, 850));
            await Task.Delay(750);
            var assistants = (AssistantsPage)frame.Content;
            var root = (Grid)assistants.Content;
            Require(Math.Abs(assistants.ActualWidth - frame.ActualWidth) < 1 && root.Padding.Left == 20, "Unexpected Assistants canvas.");
            var available = frame.ActualWidth;
            await Shot(assistants, size + "-assistants-shell.png");
            IdentityPageVisit.Open();
            await Until(() => frame.Content is IdentityPage visit && visit.ViewModel.Settings is not null && !visit.ViewModel.IsBusy);
            await Task.Delay(400);
            var identity = (IdentityPage)frame.Content;
            var workspace = (Grid)identity.FindName("Workspace");
            var scroller = (ScrollViewer)identity.FindName(ScrollerName);
            var options = (StackPanel)identity.FindName("OptionsPane");

            var frameRight = frame.TransformToVisual(shell).TransformPoint(new(frame.ActualWidth, 0)).X;
            var optionRight = options.TransformToVisual(shell).TransformPoint(new(options.ActualWidth, 0)).X;
            Require(Math.Abs(available - workspace.ActualWidth) < 1 && Math.Abs(available - identity.ActualWidth) < 1, "Identity does not fill the Assistants shell canvas.");
            Require(workspace.Padding.Left == root.Padding.Left && frameRight - optionRight is >= 27 and <= 29, "Insets or scrollbar gutter differ from the layout contract.");
            if (size == "wide") Require(options.ActualWidth > 350, "Wide settings column did not grow with the available canvas.");
            Trace($"{size} shell {shell.ActualWidth:F0} DIP: Assistants and Identity both {available:F0} DIP wide, left insets {root.Padding.Left:F0}/{workspace.Padding.Left:F0}, Identity right gutter {frameRight - optionRight:F0} DIP, scroll region {scroller.ActualWidth:F0} DIP, settings width {options.ActualWidth:F0} DIP.");
            await Shot(identity, size + "-identity-shell.png");
            Invoke((Button)identity.FindName("BackToOrigin"));
            await Until(() => frame.Content is AssistantsPage again && again.ViewModel.Assistants.Count > 0);
        }
        await CompareCanvasAsync("wide", 1500);
        await CompareCanvasAsync("narrow", 600);
        window.AppWindow.Resize(new(1320, 850));
        await Task.Delay(500);
        navigation.NavigateTo(NavigationPageKeys.SettingsPage);
        await Until(() => frame.Content is SettingsPage);
        var settings = (SettingsPage)frame.Content;
        await Until(() => Desc<Button>(settings).Any(b => b.Content as string == "View GAIA’s identity"));
        var open = Desc<Button>(settings).Single(b => b.Content as string == "View GAIA’s identity");
        Invoke(open);
        await Until(() => frame.Content is IdentityPage p && p.ViewModel.Settings is not null && !p.ViewModel.IsBusy &&
            ((ComboBox)p.FindName("Mode")).SelectedIndex >= 0);
        var page = (IdentityPage)frame.Content;
        var worker = ((TextBlock)page.FindName("WorkerState")).Text;
        Require(worker.Contains("Running", StringComparison.OrdinalIgnoreCase), "Worker heartbeat did not render.");
        Trace("The native overview displayed a running reflection worker.");
        await Shot(page, "wide-overview.png");
        var tabs = (SelectorBar)page.FindName("Sections");
        tabs.SelectedItem = (SelectorBarItem)page.FindName("JournalTab");
        await Task.Delay(250);
        Invoke((Button)page.FindName("ResetButton"));
        await Until(() => OpenDialog(frame) is not null);
        var confirmation = OpenDialog(frame) ?? throw new InvalidOperationException("Reset confirmation closed unexpectedly.");
        var description = Desc<TextBlock>(confirmation).First(t => t.Text.Contains("Affected tendencies", StringComparison.Ordinal)).Text;
        var impact = await ServiceHost.Services.GetRequiredService<Gaia.Sdk.Identity.IdentityClient>().GetImpactAsync(null);
        Require(impact.AffectedTendencies is { Count: > 0 } && impact.AffectedTendencies.All(t => description.Contains(t.Content, StringComparison.Ordinal)),
            "The fixture needs a named affected tendency rendered in the impact preview.");
        Require(confirmation.DefaultButton == ContentDialogButton.Close, "Reset must default to Cancel.");
        Trace($"Reset preview rendered {impact.AffectedTendencies.Count} named tendency and defaulted to Cancel.");
        await Shot(confirmation, "reset-preview.png");
        confirmation.Hide();
        await Task.Delay(250);

        var api = ServiceHost.Services.GetRequiredService<Gaia.Sdk.Identity.IdentityClient>();
        var list = (ScrollViewer)page.FindName(ScrollerName);
        window.AppWindow.Resize(new(562, 710));
        await Until(() => list.ScrollableHeight >= 120);
        list.ChangeView(null, 120, null, true);
        await Until(() => list.VerticalOffset >= 115);
        var expectedOffset = list.VerticalOffset;
        OpenRow(page, page.ViewModel.Entries[0].Entry.Id);
        await Until(() => list.Visibility == Visibility.Collapsed);
        Invoke((Button)page.FindName("EntryBack"));
        await Until(() => list.Visibility == Visibility.Visible && Math.Abs(expectedOffset - list.VerticalOffset) < 2);
        Trace($"Restored the narrow journal at its prior {list.VerticalOffset:F0} DIP scroll offset.");
        window.AppWindow.Resize(new(1350, 850));
        await Task.Delay(300);
        IdentityJournalRow? linked = null;
        foreach (var row in page.ViewModel.Entries.Where(row => row.Entry.Kind == "reflection"))
        {
            if ((await api.GetDetailAsync(null, row.Entry.Id)).Related.Count > 0) { linked = row; break; }
        }
        Require(linked is not null, "The fixture needs at least one linked reflection.");
        OpenRow(page, linked!.Entry.Id);
        await Task.Delay(200);
        static void Section(IdentityPage view, string tab) =>
            ((SelectorBar)view.FindName("EntrySections")).SelectedItem = (SelectorBarItem)view.FindName(tab);
        Section(page, EvidenceTabName);
        var links = (ItemsControl)page.FindName("RelatedLinks");
        await Until(() => Desc<Button>(links).Any());
        var before = ((TextBlock)page.FindName(DetailTextName)).Text;
        await Shot(page, "related-evidence-dark.png");
        Invoke(Desc<Button>(links).First());
        await Until(() => ((TextBlock)page.FindName(DetailTextName)).Text != before);
        Invoke((Button)page.FindName("EntryBack"));
        await Until(() => ((TextBlock)page.FindName(DetailTextName)).Text == before);
        await Until(() => ((StackPanel)page.FindName("EvidenceSection")).Visibility == Visibility.Visible);
        Trace("Followed a related entry and returned to the original Evidence section.");
        var targetId = Environment.GetEnvironmentVariable("GAIA_IDENTITY_EXPECTED_ENTRY");
        var selected = page.ViewModel.Entries.First(r => r.Entry.Author == "owner" && r.Entry.ProjectId is not null &&
            (targetId is null || r.Entry.Id == targetId));
        var location = (ComboBox)page.FindName("Location");
        location.SelectedItem = page.ViewModel.Scopes.Single(scope => scope.Id == selected.Entry.ProjectId);
        await Until(() => !page.ViewModel.IsBusy && page.ViewModel.Entries.All(row => row.Entry.ProjectId == selected.Entry.ProjectId));
        OpenRow(page, selected.Entry.Id);
        await Until(() => ((TextBlock)page.FindName(DetailTextName)).Text == selected.Content);
        Require(((ScrollViewer)page.FindName(ScrollerName)).Visibility == Visibility.Visible &&
                ((ScrollViewer)page.FindName("DetailScroller")).Visibility == Visibility.Visible, "Wide list and detail are not both visible.");
        await Shot(page, "wide-journal-detail.png");
        window.AppWindow.Resize(new(1470, 1140));
        foreach (var theme in new[] { ElementTheme.Light, ElementTheme.Dark })
        {
            surface.RequestedTheme = theme;
            await Until(() => page.ActualTheme == theme);
            var themeName = theme.ToString().ToLowerInvariant();
            Section(page, EvidenceTabName);
            var receipts = (ItemsControl)page.FindName("ActionReceipts");
            await Until(() => receipts.Items.Count > 0 && Desc<TextBlock>(receipts).Any(block => block.Text == "Propose an identity memory"));
            Require(Desc<TextBlock>(receipts).Any(block => block.Text == "Call 1 · Completed"), "Missing action order or outcome.");
            await Shot(page, "action-receipts-" + themeName + ".png");
            Section(page, "RevisionsTab");
            var revisions = (ItemsControl)page.FindName("History");
            await Until(() => revisions.Items.Count >= 2 && Desc<TextBlock>(revisions).Any(block => block.Text.EndsWith("Earlier version", StringComparison.Ordinal)));
            Require(Desc<TextBlock>(revisions).Any(block => block.Text.EndsWith("Current version", StringComparison.Ordinal)), "Missing current-version label.");
            await Shot(page, "revision-history-" + themeName + ".png");
            Trace($"Rendered {receipts.Items.Count} real action receipts and {revisions.Items.Count} revisions in the native {themeName} theme.");
        }
        Section(page, "EntryTab");
        window.AppWindow.Resize(new(562, 770)); await Task.Delay(350);
        Require(((ScrollViewer)page.FindName(ScrollerName)).Visibility == Visibility.Collapsed, "Narrow view did not drill down.");
        await Shot(page, "narrow-detail.png");
        foreach (var (section, theme, capture) in new[]
        {
            (EvidenceTabName, ElementTheme.Light, "narrow-evidence-light.png"),
            ("RevisionsTab", ElementTheme.Dark, "narrow-revisions-dark.png"),
        })
        {
            surface.RequestedTheme = theme;
            Section(page, section);
            await Until(() => page.ActualTheme == theme && !page.ViewModel.IsBusy);
            var detailScroll = (ScrollViewer)page.FindName("DetailScroller");
            Require(detailScroll.ScrollableWidth < 1, "Entry detail overflows horizontally at compact width.");
            await Shot(page, capture);
        }
        Section(page, "EntryTab");

        Invoke(Desc<Button>(page).Single(b => b.Content as string == "Correct"));
        const string draft = "Unsaved correction for local navigation verification";
        ((TextBox)page.FindName("Correction")).Text = draft;
        Section(page, EvidenceTabName);
        await Until(() => !page.ViewModel.IsBusy && ((StackPanel)page.FindName("EvidenceSection")).Visibility == Visibility.Visible);
        var source = (HyperlinkButton)page.FindName("OpenSourceButton");
        ((IInvokeProvider)new HyperlinkButtonAutomationPeer(source).GetPattern(PatternInterface.Invoke)).Invoke();
        await Until(() => frame.Content is ChatPage chat && ((InfoBar)chat.FindName(CitationName)).IsOpen);
        var citationChat = (ChatPage)frame.Content;
        var citation = (InfoBar)citationChat.FindName(CitationName);
        Require(citation.Message.Contains("Showing the message", StringComparison.Ordinal), "Source message could not be revealed.");
        var timeline = (ListView)citationChat.FindName("ChatListView");
        var sourceItem = citationChat.ChatViewModel.TimelineMessages.Single(item => item.Id == selected.Entry.MessageId);
        Require(timeline.ContainerFromItem(sourceItem) is ListViewItem item && sourceItem.IsIdentityCitation &&
            Desc<TextBlock>(item).Any(label => label.Text == "Cited by identity" && label.Visibility == Visibility.Visible),
            "The exact source message is missing its visible citation label.");
        await Shot(citationChat, "source-message.png");
        var commands = (CommandBar)citationChat.FindName("ChatCommands");
        commands.IsOpen = true;
        await Task.Delay(200);
        var chatIdentity = commands.SecondaryCommands.OfType<AppBarButton>().Single(b => b.Label == citationChat.ChatViewModel.IdentityLabel);
        ((IInvokeProvider)new AppBarButtonAutomationPeer(chatIdentity).GetPattern(PatternInterface.Invoke)).Invoke();
        await Until(() => frame.Content is IdentityPage fromChat && !fromChat.ViewModel.IsBusy && fromChat.ViewModel.Settings is not null &&
            fromChat.ViewModel.ScopeId == selected.Entry.ProjectId && fromChat.ViewModel.ProfileProjectId == selected.Entry.ProjectId);
        frame.GoBack();
        await Until(() => frame.Content is ChatPage again && ((InfoBar)again.FindName(CitationName)).IsOpen);
        citation = (InfoBar)((ChatPage)frame.Content).FindName(CitationName);
        Trace("The real chat command opened this identity in the context of the cited conversation’s project.");
        Invoke(Desc<Button>(citation).Single(b => b.Content as string == "Return to identity"));
        await Until(() => frame.Content is IdentityPage restored && !restored.ViewModel.IsBusy &&
            ((TextBlock)restored.FindName(DetailTextName)).Text == selected.Content);
        page = (IdentityPage)frame.Content;
        Require(page.ViewModel.ScopeId == selected.Entry.ProjectId &&
                ((SelectorBar)page.FindName("Sections")).SelectedItem == (SelectorBarItem)page.FindName("JournalTab"), "Return lost scope or journal tab.");
        Require(((StackPanel)page.FindName("Editor")).Visibility == Visibility.Visible &&
            ((TextBox)page.FindName("Correction")).Text == draft, "Source return lost the unsaved correction.");
        Require((await api.GetDetailAsync(null, selected.Entry.Id)).Entry.Content == selected.Content, "The unsaved correction was persisted.");
        Trace("Opened the exact labeled chat message and returned to the filtered journal entry with the unsaved correction intact.");
        Require(frame.CanGoBack, "Missing settings return path.");
        frame.GoBack(); await Until(() => frame.Content is SettingsPage);
        Trace("Returned to the Settings origin.");

        navigation.NavigateTo(NavigationPageKeys.AssistantsPage);
        await Until(() => frame.Content is AssistantsPage a && a.ViewModel.Assistants.Count > 0);
        var assistantList = (AssistantsPage)frame.Content;
        var choice = assistantList.ViewModel.Assistants.First();
        var assistant = choice.ToAssistant();
        assistantList.ViewModel.SelectedAssistant = choice;
        var listCommand = Desc<CommandBar>(assistantList).SelectMany(bar => bar.PrimaryCommands).OfType<AppBarButton>()
            .Single(button => button.Label == "Identity");
        await Until(() => listCommand.IsEnabled);
        ((IInvokeProvider)new AppBarButtonAutomationPeer(listCommand).GetPattern(PatternInterface.Invoke)).Invoke();
        await Until(() => frame.Content is IdentityPage fromList && fromList.ViewModel.Settings is not null &&
            ((TextBlock)fromList.FindName("PageHeading")).Text.Contains(assistant.Name, StringComparison.Ordinal));
        frame.GoBack();
        await Until(() => frame.Content is AssistantsPage);
        Trace("The Assistants list opened the selected named assistant’s own identity.");
        var factory = ServiceHost.Services.GetRequiredService<GaiaDesktop.Shared.Factories.Interfaces.IDialogFactory>();
        var edit = factory.ShowEditAssistantDialogAsync(assistant);
        await Until(() => OpenDialog(frame) is GaiaDesktop.WinUI.Views.Dialogs.EditAssistantDialog);
        var editor = OpenDialog(frame) ?? throw new InvalidOperationException("Assistant editor closed unexpectedly.");
        var descriptionBox = Desc<TextBox>(editor).Single(box => box.Header as string == "Description");
        const string temporaryDescription = "Unsaved assistant description in the native editor";
        descriptionBox.Text = temporaryDescription;
        Invoke(Desc<Button>(editor).Single(b => b.Content as string == "View this assistant’s adaptive identity"));
        await Until(() => frame.Content is IdentityPage named && named.ViewModel.Settings is not null &&
            ((TextBlock)named.FindName("PageHeading")).Text.Contains(assistant.Name, StringComparison.Ordinal));
        await Shot((IdentityPage)frame.Content, "named-identity.png");
        Invoke((Button)((IdentityPage)frame.Content).FindName("BackToOrigin"));
        await Until(() => OpenDialog(frame) is GaiaDesktop.WinUI.Views.Dialogs.EditAssistantDialog restoredEditor &&
            Desc<TextBox>(restoredEditor).Any(box => box.Header as string == "Description" && box.Text == temporaryDescription));
        (OpenDialog(frame) ?? throw new InvalidOperationException("Restored editor closed unexpectedly.")).Hide();
        Require(await edit is null, "Canceled assistant draft should not be saved.");
        Trace("Opened the selected named identity from the native assistant editor and returned with the unsaved description intact.");
        IdentityPageVisit.Open();
        await Until(() => frame.Content is IdentityPage leaving && leaving.ViewModel.Settings is not null);
        navigation.NavigateTo(NavigationPageKeys.SettingsPage);
        await Until(() => frame.Content is SettingsPage && !frame.CanGoBack);
        Trace("Starting a new shell destination discarded the previous identity return chain.");
    }

    private static ContentDialog? OpenDialog(Frame frame) =>
        VisualTreeHelper.GetOpenPopupsForXamlRoot(frame.XamlRoot).SelectMany(popup => Desc<ContentDialog>(popup.Child)).FirstOrDefault();

    private static void OpenRow(IdentityPage page, string id)
    {
        var button = Desc<Button>((FrameworkElement)page.FindName("JournalPane")).First(b => b.Tag is IdentityJournalRow row && row.Entry.Id == id);
        Invoke(button);
    }

    private static void Invoke(Button button) => ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();

    private static IEnumerable<T> Desc<T>(DependencyObject? root) where T : DependencyObject
    {
        if (root is null) yield break;
        if (root is T current) yield return current;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Desc<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    private static async Task Until(Func<bool> ready)
    {
        for (var i = 0; i < 350; i++)
        {
            if (ready()) return;
            await Task.Delay(100);
        }
        throw new TimeoutException("Timed out waiting for the live Windows view.");
    }

    private static T Required<T>([System.Diagnostics.CodeAnalysis.NotNull] T? value,
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? expression = null) where T : class
        => value ?? throw new InvalidOperationException($"Missing required acceptance value: {expression}");

    private static void Require([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static async Task Shot(UIElement view, string name)
    {
        await Task.Delay(550);
        var image = new RenderTargetBitmap();
        await image.RenderAsync(view is Page ? view.XamlRoot.Content : view);
        var pixels = await image.GetPixelsAsync();
        Require(image.PixelWidth > 100, "No rendered page.");
        using var output = File.Create(Path.Combine(DirectoryPath, name));
        using var stream = output.AsRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            (uint)image.PixelWidth, (uint)image.PixelHeight, 96, 96, pixels.ToArray());
        await encoder.FlushAsync();
    }
}
