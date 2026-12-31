#nullable enable

using System;
using System.Globalization;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Conversations;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.WinUI.Views.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Acceptance;

internal sealed partial class IdentityPageSmoke
{
    private const string ContentFrameName = "ContentFrame";
    private const string ConversationDraft = "Can we check the latest run?";
    private const string ReleaseChatId = "release";
    private const string ReleaseChatTitle = "Framework release";
    private const string TodayChatId = "today";

    private static void ConfigureConversations(IServiceCollection services, Access access)
    {
        ConfigureContext(services, access);
        var server = new ConversationServer();
        var client = new HttpClient(server);
        services.AddSingleton(server);
        services.AddSingleton<IConversationsClient>(new ConversationsClient(client, access, access, access));
        services.AddSingleton<Gaia.Sdk.Runs.IRunsClient>(new Gaia.Sdk.Runs.RunsClient(client, access, access, access));
    }

    private sealed class ConversationServer : HttpMessageHandler
    {
        private int revision;
        private bool pinned = true;
        public int PreviewReads;
        public int LegacyReads;
        public int Receipts;
        public int Pages;

        private object Chat(string id, string title, int day) => new
        {
            id, title, model = "GAIA", createdAt = new DateTimeOffset(2026, 12, day, 10, 0, 0, TimeSpan.Zero),
            summaryVersion = 1 + revision, pinRevision = revision, messagePagingSupported = true, fresh = id == "fresh",
            pinnedAt = pinned && id == ReleaseChatId ? "2026-12-22T10:00:00Z" : null,
            latestMessageSequence = 100000, lastReadMessageSequence = id == ReleaseChatId ? 99800 : 100000, hasUnread = id == ReleaseChatId
        };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            Require(uri.IsLoopback, "Unexpected remote request.");
            var path = uri.AbsolutePath;
            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            if (request.Method == HttpMethod.Put && path.EndsWith("/release/pin", StringComparison.Ordinal))
            {
                var body = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
                Require(body.GetProperty("pinRevision").GetInt32() == revision, "Wrong pin revision.");
                pinned = body.GetProperty("pinned").GetBoolean();
                revision++;
                return Json(Chat(ReleaseChatId, ReleaseChatTitle, 15));
            }

            if (path.EndsWith("/read", StringComparison.Ordinal))
            {
                Receipts++;
                return Json(new { lastReadMessageSequence = 100000 });
            }

            Require(request.Method == HttpMethod.Get, "Unexpected write.");
            if (path.EndsWith("/conversations", StringComparison.Ordinal))
            {
                return Json(new[] { Chat(TodayChatId, "Release planning", 22), Chat("fresh", "Dinner ideas", 21),
                    Chat("android", "Release planning", 20), Chat(ReleaseChatId, ReleaseChatTitle, 15) });
            }
            if (path.EndsWith("/runs", StringComparison.Ordinal))
                return Json(new { runs = Array.Empty<object>() });
            if (path.EndsWith("/messages", StringComparison.Ordinal))
                LegacyReads++;
            if (!path.EndsWith("/messages/page", StringComparison.Ordinal))
                return Json(Array.Empty<object>());

            return MessagePage(path, query);
        }

        private HttpResponseMessage MessagePage(string path, System.Collections.Specialized.NameValueCollection query)
        {
            Pages++;
            var archive = path.Contains("/release/", StringComparison.Ordinal);
            if (archive)
            {
                Require(query["sourceConversationId"] == TodayChatId && query["answerMessageId"] == "m100000" &&
                    query["aroundMessageId"] == "m250", "Wrong preview scope.");
                PreviewReads++;
            }

            var limit = int.Parse(query["limit"]!, CultureInfo.InvariantCulture);
            int end;
            if (archive)
                end = 250 + limit / 2;
            else if (query["before"] == null)
                end = 100000;
            else
                end = int.Parse(query["before"]!, CultureInfo.InvariantCulture);
            return PageResponse(archive, end, limit);
        }

        private static HttpResponseMessage PageResponse(bool archive, int end, int limit)
        {
            var messages = Enumerable.Range(end - limit + 1, limit).Select(sequence => new
            {
                id = $"m{sequence}", sequence, role = sequence % 2 == 0 ? "assistant" : "user",
                conversationId = archive ? ReleaseChatId : TodayChatId,
                content = new[] { new { type = "text", text = sequence switch
                {
                    250 => "We agreed to ship the Framework SDK after the Windows compatibility run. Android has its own release checklist.",
                    100000 => "We agreed to wait for the Windows compatibility run before shipping the Framework SDK. I haven’t checked its current status.",
                    99999 => "The Framework one. What did we decide?",
                    99998 => "Do you mean the Framework SDK release or the Android release?",
                    99997 => "Where did we leave yesterday’s release?",
                    _ => sequence % 2 == 0 ? $"I’ve recorded the decision for milestone {sequence / 2:N0}." :
                        $"Save the release notes for milestone {(sequence + 1) / 2:N0}."
                } } },
                conversationSources = sequence == 100000 ? new[] { new { conversationId = ReleaseChatId, messageId = "m250",
                    title = ReleaseChatTitle, timestamp = "2026-12-21T18:00:00Z" } } : null
            });
            return Json(new { messages, olderCursor = (end - limit).ToString(CultureInfo.InvariantCulture),
                newerCursor = end == 100000 ? null : "newer", latestMessageSequence = 100000, atLatest = end == 100000 });
        }

        private static HttpResponseMessage Json(object data) => new() { Content = JsonContent.Create(data) };
    }

    private static async Task VerifyHandoffAsync(Frame frame, Grid surface, string handoffId)
    {
        Require(Guid.TryParse(handoffId, out _), "Specify the voice handoff conversation.");
        frame.Navigate(typeof(ChatsPage));
        await Until(() => frame.Content is ChatsPage { IsLoaded: true } ready && ready.ViewModel.HasChats);
        var chats = (ChatsPage)frame.Content;
        var handoff = chats.ViewModel.Chats.Single(row => row.Id == handoffId);
        chats.ViewModel.SelectedChat = handoff;
        var content = (Frame)chats.FindName(ContentFrameName);
        content.Navigate(typeof(ChatPage), handoff.ToDto());
        await Until(() => content.Content is ChatPage { IsLoaded: true } page &&
            page.ChatViewModel.Messages.Any(message => message.Role == "assistant"));
        var chat = (ChatPage)content.Content;
        var answers = chat.ChatViewModel.Messages.Where(message => message.Role == "assistant").ToList();

        if (Environment.GetEnvironmentVariable("GAIA_WINDOWS_RECALL_DISABLED") == "true")
        {
            Require(answers.All(answer => !answer.HasConversationSources && string.IsNullOrEmpty(answer.SourceLabel)),
                "A prior discussion is still linked in a saved answer.");
            await Shot(surface, "recall-disabled.png");
            Require(!Desc<HyperlinkButton>(chat).Any(link => link.Visibility == Visibility.Visible &&
                link.Tag is ChatMessageViewModel answer && answers.Contains(answer)), "A source is still visible.");
            Trace($"With recall disabled, {answers.Count} assistant replies in the voice handoff had zero source links.");
            return;
        }

        await Shot(surface, "voice-handoff.png");
        var count = 0;
        foreach (var answer in answers.Where(row => row.HasConversationSources))
        {
            foreach (var source in Required(answer.ConversationSources))
            {
                var timer = Stopwatch.StartNew();
                var preview = await chat.ChatViewModel.PreviewSourceAsync(answer, source);
                Require(preview?.Messages.Any(row => row.Id == source.MessageId && row.ConversationId == source.ConversationId) ?? false,
                    "Missing or mismatched voice source.");
                var sequence = preview.Messages.Single(row => row.Id == source.MessageId).Sequence;
                Trace($"Voice source {++count} resolved at sequence {sequence} in a {preview.Messages.Count}-message preview in {timer.ElapsedMilliseconds}ms.");
            }
        }

        Require(count > 0, "The active recall fixture has no eligible sources.");
        if (answers.FirstOrDefault(answer => answer.ConversationSources is { Length: > 1 }) is { } multiple)
            await VerifySourceNavigationAsync(frame, chat, multiple);
    }

    private static async Task VerifySourceNavigationAsync(Frame frame, ChatPage page, ChatMessageViewModel answer)
    {
        var list = (ListView)page.FindName("ChatListView");
        list.ScrollIntoView(answer);
        await Until(() => list.ContainerFromItem(answer) is ListViewItem);
        var link = Desc<HyperlinkButton>(list).Single(item => item.Tag == answer);
        Require(AutomationProperties.GetName(link) == answer.SourceLabel, "Source count is not accessible.");
        ((IInvokeProvider)new HyperlinkButtonAutomationPeer(link).GetPattern(PatternInterface.Invoke)).Invoke();

        var choices = Required(answer.ConversationSources);
        await Until(() => OpenDialog(frame)?.Title as string == $"1 of {choices.Length} · {choices[0].Title}");
        var dialog = OpenDialog(frame)!;
        await Shot(dialog, "source-first.png");
        Invoke(Desc<Button>(dialog).Single(button => button.Content as string == "Next source"));
        await Until(() => dialog.Title as string == $"2 of {choices.Length} · {choices[1].Title}");
        await Shot(dialog, "source-next.png");
        dialog.Hide();
        await Until(() => OpenDialog(frame) == null);
        Trace("Opened both cited messages in one dialog and returned to the answer.");
    }

    private static async Task<bool> InvokePinShortcutAsync(ChatsPage chats)
    {
        var handled = chats.TryPinShortcut(out var operation);
        await operation;
        return handled;
    }

    private async Task VerifySharedChatsAsync(Frame frame, Grid surface, IConversationsClient client, string pinnedId)
    {
        var recentId = Environment.GetEnvironmentVariable("GAIA_WINDOWS_SHARED_ANDROID")
            ?? throw new InvalidOperationException("Specify the second release conversation.");
        Require(Guid.TryParse(recentId, out _) && Guid.TryParse(pinnedId, out _) && recentId != pinnedId, "Invalid demo chat pair.");

        frame.Navigate(typeof(ChatsPage));
        await Until(() => frame.Content is ChatsPage { IsLoaded: true } ready && ready.ViewModel.HasChats);
        var chats = (ChatsPage)frame.Content;
        var vm = chats.ViewModel;
        var earlier = vm.Chats.Single(chat => chat.Id == pinnedId);
        var later = vm.Chats.Single(chat => chat.Id == recentId);
        var reconnect = Environment.GetEnvironmentVariable("GAIA_WINDOWS_RECONNECTED") == "true";
        var content = await OpenSharedChatAsync(chats, surface, earlier, later, reconnect);

        if (reconnect && Environment.GetEnvironmentVariable("GAIA_WINDOWS_VERIFY_PIN") == "true")
        {
            await VerifySharedPinAsync(chats, content, surface, client, earlier, later, recentId);
        }

        if (Environment.GetEnvironmentVariable("GAIA_WINDOWS_SEND_RELEASE") == "true")
        {
            var target = await client.GetConversationByIdAsync(recentId);
            Require(!reconnect && target?.LatestMessageSequence == 49998 && target.Model == "openai/gpt-5.4-mini",
                "The seeded release conversation changed. Refusing to send.");
            var runs = ServiceHost.Services.GetRequiredService<Gaia.Sdk.Runs.IRunsClient>();
            var run = await runs.CreateRunAsync(new()
            {
                ConversationId = recentId,
                Model = target!.Model,
                Tools = [],
                Content = [new() { Type = "text", Text = "The Android release cleared packaging. Our next step is the emulator smoke test. Please acknowledge briefly." }]
            });
            Trace("Windows SDK run accepted in the newer Release chat.");

            for (var attempt = 0; attempt < 90; attempt++)
            {
                await Task.Delay(900);
                var state = await runs.GetRunAsync(run.RunId);
                if (state.Status == "completed")
                    break;
                Require(state.Status is not ("failed" or "cancelled"), "The Windows run did not complete.");
            }

            var after = await client.GetMessagePageAsync(recentId, new(IncludeIntermediate: true));
            Require(after.AtLatest && after.Messages[^1].Sequence == 50000 && after.Messages[^2].Id == run.TriggerMessageId, "Wrong release messages.");
            Trace("Signed-in Windows SDK verified the new Android decision and acknowledgment at sequences 49,999 and 50,000.");
            await vm.LoadChats();
            Require(vm.PinnedChats.Any(row => row.Id == pinnedId) && vm.RecentChats.Any(row => row.Id == recentId), "Released items intermingled.");
        }
    }

    private static async Task VerifySharedPinAsync(ChatsPage chats, Frame content, Grid surface,
        IConversationsClient client, ConversationViewModel earlier, ConversationViewModel later, string recentId)
    {
        var vm = chats.ViewModel;
        Require(later.PinRevision == 0 && later.LatestMessageSequence == 50000, "Unexpected shared pin fixture.");
        var page = (ChatPage)content.Content;
        page.ChatViewModel.UserInput = "Can we run the emulator smoke test?";
        var recentList = (ListView)chats.FindName("ChatsListView");
        recentList.ScrollIntoView(later);
        await Until(() => recentList.ContainerFromItem(later) is ListViewItem);
        var row = (ListViewItem)recentList.ContainerFromItem(later);
        Require(row.Focus(FocusState.Keyboard) && await InvokePinShortcutAsync(chats), "Native keyboard pin rejected.");
        await Until(() => later.IsPinned && !later.PinPending);

        try
        {
            var pinned = await client.GetConversationByIdAsync(recentId);
            Require(pinned?.PinnedAt != null && pinned.PinRevision == 1 && vm.PinnedChats.Single() == later &&
                !vm.RecentChats.Contains(later) && vm.RecentChats.Contains(earlier), "Shared pin was not saved exactly once.");
            Require(earlier.ActivityHint != later.ActivityHint && earlier.ActivityHint.Length > 0 && later.ActivityHint.Length > 0,
                "Duplicate titles lack activity labels.");
            Trace($"Keyboard pinned 50,000-message release at {pinned.PinnedAt:O}, revision {pinned.PinRevision}.");
            await Shot(surface, "shared-keyboard-pin.png");
            surface.RequestedTheme = ElementTheme.Light;
            await Shot(surface, "shared-keyboard-pin-light.png");
        }
        finally
        {
            if (later.IsPinned && later.PinRevision == 1)
                await vm.TogglePinAsync(later);
        }

        var final = await client.GetConversationByIdAsync(recentId);
        Require(final is { PinnedAt: null, PinRevision: 2 } && vm.SelectedChat == later && vm.RecentChats.Contains(later) &&
            page.ChatViewModel.UserInput == "Can we run the emulator smoke test?", "Shared unpin lost selection or draft.");
        Trace("Refetched unpinned state at revision 2 with the selection and draft preserved.");
        await Shot(surface, "shared-restored.png");
    }

    private static async Task<Frame> OpenSharedChatAsync(ChatsPage chats, Grid surface, ConversationViewModel earlier,
        ConversationViewModel later, bool reconnect)
    {
        var vm = chats.ViewModel;
        Require(earlier.Title == "Release" && later.Title == earlier.Title && vm.Chats.IndexOf(later) < vm.Chats.IndexOf(earlier),
            "The two release chats should keep their activity order.");
        Require(vm.PinnedChats.Contains(earlier) == !reconnect && vm.RecentChats.Contains(earlier) == reconnect &&
            vm.RecentChats.Contains(later) && !vm.PinnedChats.Contains(later), "Unexpected shared pin state.");
        Trace($"WinUI matched both Release conversations. Older pinned {earlier.IsPinned}, revision {earlier.PinRevision}, newer first by activity.");

        var content = (Frame)chats.FindName(ContentFrameName);
        vm.SelectedChat = later;
        content.Navigate(typeof(ChatPage), later.ToDto());
        await Until(() => content.Content is ChatPage { IsLoaded: true } page && page.ChatViewModel.Messages.Count > 0);
        await Shot(surface, reconnect ? "shared-reconnected.png" : "shared-pins.png");
        return content;
    }

    private async Task VerifyLiveConversationsAsync(INavigationService navigation)
    {
        var frame = new Frame();
        navigation.MainFrame = frame;
        var surface = (Grid)Microsoft.UI.Xaml.Markup.XamlReader.Load("""
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" RequestedTheme="Dark" Background="{ThemeResource SolidBackgroundFillColorBaseBrush}" />
            """);
        surface.Children.Add(frame);
        var window = new Window { Content = surface, Title = "GAIA local conversation check" };
        typeof(App).GetProperty(nameof(MainWindow))!.SetValue(null, window);
        window.AppWindow.MoveAndResize(new(-3500, 40, 1280, 936));
        window.Activate();

        if (Environment.GetEnvironmentVariable("GAIA_WINDOWS_VOICE_HANDOFF") is string handoffId)
        {
            await VerifyHandoffAsync(frame, surface, handoffId);
            return;
        }

        var client = ServiceHost.Services.GetRequiredService<IConversationsClient>();
        if (Environment.GetEnvironmentVariable("GAIA_WINDOWS_SHARED_PIN") is string pinnedId)
        {
            await VerifySharedChatsAsync(frame, surface, client, pinnedId);
            return;
        }

        var list = await client.GetConversationsAsync();
        var desktop = list.Conversations.Single(row => row.Title == "Desktop testing");
        var atlas = list.Conversations.Single(row => row.Title == "Atlas release journal");
        Require(atlas.LatestMessageSequence == 100000 && desktop.LatestMessageSequence == 6 &&
            desktop.PinRevision.HasValue && desktop.PinnedAt == null, "Unexpected fixture.");
        Trace($"Loopback signed-in Windows SDK. Atlas pin revision {atlas.PinRevision}, pinned {atlas.PinnedAt.HasValue}.");
        await VerifyAtlasTimingAsync(client, atlas.Id);
        var initial = await client.GetMessagePageAsync(atlas.Id, new(Limit: 100, IncludeIntermediate: true));
        // The fixture UUID is supplied by the caller, never inferred from a sequence.
        var anchor = Environment.GetEnvironmentVariable("GAIA_WINDOWS_ANCHOR") ?? throw new InvalidOperationException("Specify the fixture citation.");
        Require(initial.Messages.Count == 100 && initial.Messages.All(row => row.Id != anchor), "Expected a deep anchor.");
        var cited = await client.GetMessagePageAsync(atlas.Id, new(AroundMessageId: anchor, IncludeIntermediate: true));
        Require(cited.Messages.Single(row => row.Id == anchor).Sequence == 250 && !cited.AtLatest, "Wrong citation.");

        frame.Navigate(typeof(ChatsPage));
        await Until(() => frame.Content is ChatsPage { IsLoaded: true } ready && ready.ViewModel.HasChats);
        var chats = (ChatsPage)frame.Content;
        var vm = chats.ViewModel;
        var own = vm.Chats.Single(chat => chat.Id == desktop.Id);
        var archive = vm.Chats.Single(chat => chat.Id == atlas.Id);
        var content = (Frame)chats.FindName(ContentFrameName);
        vm.SelectedChat = own;
        await vm.TogglePinAsync(own);
        Require(own.IsPinned && vm.PinnedChats.Count(row => row.Id == own.Id) == 1 && !vm.RecentChats.Contains(own), "Pin failed.");
        try
        {
            var pinned = await client.GetConversationByIdAsync(Required(own.Id));
            Require(pinned?.PinnedAt != null && pinned.LastReadMessageSequence == desktop.LastReadMessageSequence, "Pin changed receipt.");
            Trace($"Desktop pin confirmed, revision {pinned.PinRevision}. Read sequence preserved.");
            content.Navigate(typeof(ChatPage), own.ToDto());
            await Until(() => content.Content is ChatPage { IsLoaded: true } chat && chat.ChatViewModel.Messages.Count == 6);
            var page = (ChatPage)content.Content;
            page.ChatViewModel.UserInput = "Which decision should we check next?";
            await Shot(surface, "desktop-pinned.png");
            var answer = page.ChatViewModel.Messages.LastOrDefault(row => row.HasConversationSources);
            if (answer != null)
            {
                var link = Desc<HyperlinkButton>(page).Single(button => button.Tag == answer);
                ((IInvokeProvider)new HyperlinkButtonAutomationPeer(link).GetPattern(PatternInterface.Invoke)).Invoke();
                await Until(() => OpenDialog(frame)?.Title as string == atlas.Title);
                var modal = OpenDialog(frame)!;
                await Shot(modal, "desktop-source.png");
                modal.Hide();
                await Until(() => OpenDialog(frame) == null);
                Trace("Scoped source opened against the real server.");
            }

            vm.SelectedChat = archive;
            content.Navigate(typeof(ChatPage), new IdentitySourceTarget(archive.ToDto(), anchor));
            await Until(() => content.Content is ChatPage { IsLoaded: true } chat &&
                chat.ChatViewModel.Messages.Any(message => message.IsIdentityCitation));
            var view = ((ChatPage)content.Content).ChatViewModel;
            Require(view.Messages.Single(message => message.IsIdentityCitation).PersistedSequence == 250 &&
                view.Messages.Count <= 50 && view.HasOlderMessages && view.HasNewerMessages, "Citation window mismatch.");
            await Shot(surface, "atlas-citation.png");
            surface.RequestedTheme = ElementTheme.Light;
            await Shot(surface, "atlas-citation-light.png");
            var refreshed = await client.GetConversationByIdAsync(atlas.Id);
            Require(refreshed != null && refreshed.LastReadMessageSequence == atlas.LastReadMessageSequence,
                "The original read sequence changed.");
            Trace($"Windows focused Atlas message 250 directly. {view.Messages.Count} rows. Atlas read sequence unchanged.");
            vm.SelectedChat = own;
            content.Navigate(typeof(ChatPage), own.ToDto());
            await Until(() => content.Content is ChatPage { IsLoaded: true } chat && chat.ChatViewModel.Messages.Count == 6);
            Require(((ChatPage)content.Content).ChatViewModel.UserInput == "Which decision should we check next?", "Lost draft.");
        }
        finally
        {
            await vm.TogglePinAsync(own);
            Require(!own.IsPinned && (await client.GetConversationByIdAsync(Required(own.Id))) is { PinnedAt: null }, "Unpin failed.");
            Trace($"Desktop unpin confirmed, revision {own.PinRevision}.");
        }
        await Shot(surface, "desktop-unpinned.png");
    }

    private static async Task VerifyAtlasTimingAsync(IConversationsClient client, string atlasId)
    {
        var timings = new long[9];
        for (var index = 0; index < timings.Length; index++)
        {
            var timer = Stopwatch.StartNew();
            var tail = await client.GetMessagePageAsync(atlasId, new(IncludeIntermediate: true));
            timings[index] = timer.ElapsedMilliseconds;
            Require(tail.AtLatest && tail.Messages.Count == 50 && tail.Messages[^1].Sequence == 100000 &&
                tail.Messages[0].Sequence == 99951 && tail.OlderCursor != null, "Unexpected tail.");
            if (index == 0)
            {
                var prior = await client.GetMessagePageAsync(atlasId, new(Before: tail.OlderCursor, IncludeIntermediate: true));
                var next = await client.GetMessagePageAsync(atlasId, new(After: prior.NewerCursor, IncludeIntermediate: true));
                Require(prior.Messages[0].Sequence == 99901 && prior.Messages[^1].Sequence == 99950 && prior.NewerCursor != null &&
                    next.Messages.Select(row => row.Id).SequenceEqual(tail.Messages.Select(row => row.Id)), "Forward/backward mismatch.");
            }
        }

        Array.Sort(timings);
        Trace($"Atlas 100,000 rows, verified sequences 99901–100000 and forward/backward parity. Nine tail SDK reads p50 {timings[4]}ms, p95 {timings[^1]}ms.");
    }

    private async Task VerifyConversationsAsync(INavigationService navigation)
    {
        var frame = new Frame();
        navigation.MainFrame = frame;
        var surface = (Grid)Microsoft.UI.Xaml.Markup.XamlReader.Load("""
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" RequestedTheme="Dark" Background="{ThemeResource SolidBackgroundFillColorBaseBrush}" />
            """);
        surface.Children.Add(frame);
        var window = new Window { Content = surface, Title = "GAIA conversation acceptance" };
        typeof(App).GetProperty(nameof(MainWindow))!.SetValue(null, window);
        window.AppWindow.MoveAndResize(new(-3500, 40, 1240, 920));
        window.Activate();
        var server = ServiceHost.Services.GetRequiredService<ConversationServer>();
        frame.Navigate(typeof(ChatsPage));
        await Until(() => frame.Content is ChatsPage { IsLoaded: true } ready && ready.ViewModel.HasChats);
        var chats = (ChatsPage)frame.Content;
        var vm = chats.ViewModel;
        var pinned = vm.PinnedChats.Single();
        var recentList = await VerifyKeyboardPinAsync(chats, pinned);
        var selected = vm.SelectedChat = vm.RecentChats[0];
        var content = (Frame)chats.FindName(ContentFrameName);
        content.Navigate(typeof(ChatPage), selected.ToDto());
        await Until(() => content.Content is ChatPage { IsLoaded: true } chat && chat.ChatViewModel.Messages.Count == 50);
        var page = (ChatPage)content.Content;
        var model = page.ChatViewModel;
        model.UserInput = ConversationDraft;
        var list = (ListView)page.FindName("ChatListView");
        await Until(() => list.IsEnabled && list.ContainerFromItem(model.Messages[^1]) != null);
        var answer = model.Messages[^1];
        Require(answer.PersistedSequence == 100000 && server.Pages == 1, "Initial read was not one tail page.");
        var source = Desc<HyperlinkButton>(list).Single(b => b.Tag == answer);
        Require(AutomationProperties.GetName(source).Contains(ReleaseChatTitle, StringComparison.Ordinal), "Missing source name.");
        await Until(() => source.TransformToVisual(list).TransformPoint(default).Y + source.ActualHeight <= list.ActualHeight + 1);
        var composer = (Control)page.FindName("InputTextBox");
        Require(composer.Focus(FocusState.Keyboard) && !await InvokePinShortcutAsync(chats), "Pin shortcut took over the composer.");
        Require(model.UserInput == ConversationDraft && !selected.IsPinned, "Composer shortcut changed the chat.");
        Trace("Focused composer ignored the pin shortcut without losing the draft.");

        await Shot(surface, "chats-dark.png");
        Require(!Desc<InfoBar>(page).Any(bar => bar.IsOpen && bar.Severity == InfoBarSeverity.Warning), "Unexpected chat warning.");
        surface.RequestedTheme = ElementTheme.Light;
        await Shot(surface, "chats-light.png");
        ((IInvokeProvider)new HyperlinkButtonAutomationPeer(source).GetPattern(PatternInterface.Invoke)).Invoke();
        await Until(() => OpenDialog(frame)?.Title as string == ReleaseChatTitle);
        var dialog = OpenDialog(frame)!;
        await Shot(dialog, "source-preview.png");
        Invoke(Desc<Button>(dialog).Single(b => b.Content as string == "Show context"));
        await Until(() => server.PreviewReads == 2 && dialog.PrimaryButtonText == "");
        await Shot(dialog, "source-context.png");
        var events = ServiceHost.Services.GetRequiredService<GaiaDesktop.Shared.Services.Events.IEventAggregator>();
        events.PublishChatUpdated(new() { Conversation = new() { Id = ReleaseChatId, Fresh = true } });
        await Until(() => dialog.Title as string == "Source unavailable" && !answer.HasConversationSources);
        Require(!Desc<TextBlock>(dialog).Any(text => text.Text.Contains("compatibility run", StringComparison.Ordinal)),
            "Changing the origin to Fresh left an excerpt in the open dialog.");
        Trace("A Fresh source update cleared the open preview and the source link.");
        dialog.Hide();
        await Until(() => OpenDialog(frame) == null);
        Require(model.UserInput == ConversationDraft && pinned.HasUnread && server.Receipts == 0, "Preview changed draft or read state.");
        Trace("Read-only source m250 opened from m100000, draft retained and zero receipts.");
        await VerifyPageWindowAsync(page, list, answer, surface, server);

        window.AppWindow.MoveAndResize(new(-3500, 40, 600, 610));
        var split = (SplitView)chats.FindName("splitView");
        await Until(() => split.DisplayMode == SplitViewDisplayMode.Overlay && !split.IsPaneOpen);
        vm.IsChatsPaneOpen = true;
        await Until(() => split.IsPaneOpen);
        await Shot(surface, "compact-pins.png");

        var group = (Expander)chats.FindName("PinnedGroup");
        group.IsExpanded = false;
        await Shot(surface, "compact-recent.png");
        Require(recentList.ActualHeight > 0 && vm.SelectedChat == selected &&
            model.UserInput == ConversationDraft, "Compact sidebar affected the current chat.");
        group.IsExpanded = true;
        vm.IsChatsPaneOpen = false;
        await Shot(surface, "compact-chat.png");
        Trace("Narrow overlay, collapsed pins and restored chat preserved the selected row and draft.");
    }

    private static async Task VerifyPageWindowAsync(ChatPage page, ListView list, ChatMessageViewModel answer,
        Grid surface, ConversationServer server)
    {
        var model = page.ChatViewModel;
        list.ScrollIntoView(model.Messages[0], ScrollIntoViewAlignment.Leading);
        await Task.Delay(300);
        Invoke((Button)page.FindName("LoadEarlier"));
        await Until(() => model.Messages.Count == 100);
        Require(model.Messages[0].PersistedSequence == 99901 && model.Messages[^1] == answer, "Prepend changed the live tail.");
        for (var count = 150; count <= 200; count += 50)
            Require(await model.LoadOlderAsync(), "Older page failed.");
        Require(await model.LoadOlderAsync() && model.ShowJumpToLatest, "Jump to latest was not available.");
        list.ScrollIntoView(model.Messages[0], ScrollIntoViewAlignment.Leading);
        await Task.Delay(250);
        Desc<ScrollViewer>(list).First().ChangeView(null, 0, null, true);
        await Shot(surface, "earlier.png");
        Invoke((Button)page.FindName("JumpLatest"));
        await Until(() => model.Messages.Count == 50 && !model.ShowJumpToLatest);
        Require(model.Messages[^1].Id == "m100000" && model.UserInput == ConversationDraft, "Jump lost the draft or latest reply.");
        Require(!model.Messages[^1].HasConversationSources, "Reloading a page restored a Fresh source.");
        Trace("Bounded at 200 saved rows after four prepends. Jump to latest restored the draft and m100000 without the revoked source.");
        Require(server.LegacyReads == 0 && server.Receipts == 0, "Unexpected full read or receipt.");
        Trace("Paged history with 100,000 synthetic messages, 50 initial rows, 100 after prepend. No legacy reads.");
    }

    private static async Task<ListView> VerifyKeyboardPinAsync(ChatsPage chats, ConversationViewModel pinned)
    {
        var vm = chats.ViewModel;
        Require(pinned.HasUnread && vm.RecentChats.Count == 3 && vm.RecentChats[0].Id == TodayChatId, "Incorrect grouping.");
        Require(vm.RecentChats[0].DisplayTitle == "Release planning (2)" && vm.RecentChats[^1].DisplayTitle == "Release planning (1)",
            "Duplicate titles did not retain creation order.");
        var pinnedList = (ListView)chats.FindName("PinnedListView");
        await Until(() => pinnedList.ContainerFromItem(pinned) is ListViewItem);
        var actions = Desc<Button>((ListViewItem)pinnedList.ContainerFromItem(pinned)).First(b => b.Flyout is MenuFlyout);
        var menu = (MenuFlyout)actions.Flyout;
        var unpin = menu.Items.OfType<MenuFlyoutItem>().Single(item => item.Text == "Unpin chat");
        Require(AutomationProperties.GetName(unpin) == "Unpin chat" && unpin.KeyboardAcceleratorTextOverride == "Ctrl+Shift+P", "Missing pin command.");
        vm.SelectedChat = pinned;
        Require(((ListViewItem)pinnedList.ContainerFromItem(pinned)).Focus(FocusState.Keyboard), "Keyboard focus unavailable.");
        Require(await InvokePinShortcutAsync(chats), "Keyboard command failed.");
        await Until(() => !pinned.IsPinned && !pinned.PinPending);
        Require(!vm.HasPins && vm.RecentChats[^1] == pinned && vm.SelectedChat == pinned && !pinned.PinPending, "Unpin lost selection.");
        var recentList = (ListView)chats.FindName("ChatsListView");
        await Until(() => recentList.ContainerFromItem(pinned) is ListViewItem { FocusState: FocusState.Keyboard });
        Require(await InvokePinShortcutAsync(chats), "The moved chat could not be pinned again from the keyboard.");
        await Until(() => pinned.IsPinned && !pinned.PinPending);
        await Until(() => pinnedList.ContainerFromItem(pinned) is ListViewItem { FocusState: FocusState.Keyboard });
        Require(vm.PinnedChats.Single() == pinned && pinned.HasUnread && !pinned.PinPending, "Pin changed receipt.");
        Trace("Pin and unpin preserved selection, unread and recent order.");
        return recentList;
    }
}
