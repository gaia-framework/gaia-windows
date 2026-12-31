using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using ChatMessage = Gaia.Sdk.Contracts.Models.Chat.ChatMessage;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class ChatPage
{
    private readonly Dictionary<SelectorItem, CancellationTokenSource> _historyLoads = [];
    private bool _paging;
    private bool _activeWindow = true;
    private ContentDialog? _sourceDialog;
    private ChatMessageViewModel? _sourceAnswer;
    private DateTime _nextReceipt;

    private void ActivationChanged(object sender, WindowActivatedEventArgs args)
    {
        _activeWindow = args.WindowActivationState != WindowActivationState.Deactivated;
        ReportVisibleBoundary();
    }

    private void TrackHistoryContainer(ContainerContentChangingEventArgs args)
    {
        if (_historyLoads.Remove(args.ItemContainer, out var previous))
        {
            previous.Cancel();
            previous.Dispose();
        }

        if (_conversationReleased || args.InRecycleQueue || args.Item is not ChatMessageViewModel row ||
            !row.Content.Any(item => !string.IsNullOrEmpty(item.MediaId)))
            return;

        var load = new CancellationTokenSource();
        _historyLoads[args.ItemContainer] = load;
        _ = ChatViewModel.RefreshVisibleMediaAsync(row, load.Token);
    }

    private void EndHistoryView()
    {
        _sourceDialog?.Hide();
        foreach (var load in _historyLoads.Values)
        {
            load.Cancel();
            load.Dispose();
        }
        _historyLoads.Clear();
    }

    private void ReportVisibleBoundary()
    {
        if (!_activeWindow || _sourceDialog != null || !IsLoaded || _conversationReleased || _isInitializingChat || _paging ||
            _pendingInitialScrollToBottom || !ChatViewModel.CurrentConversation.HasUnread || DateTime.UtcNow < _nextReceipt ||
            ChatListView.ItemsPanelRoot is not ItemsStackPanel panel || panel.LastVisibleIndex < 0)
            return;

        for (var index = Math.Min(panel.LastVisibleIndex, ChatViewModel.TimelineMessages.Count - 1);
            index >= Math.Max(0, panel.FirstVisibleIndex); index--)
        {
            if (ChatListView.ContainerFromIndex(index) is not ListViewItem item || item.ActualHeight <= 0)
                continue;

            var row = ChatViewModel.TimelineMessages[index];
            var bottom = item.TransformToVisual(ChatListView).TransformPoint(new Point(0, item.ActualHeight)).Y;
            if (bottom <= 0 || bottom > ChatListView.ActualHeight + 1 || string.IsNullOrEmpty(row.Id))
                continue;

            _nextReceipt = DateTime.UtcNow.AddMilliseconds(350);
            _ = ChatViewModel.ObserveVisibleMessageAsync(row);
            return;
        }
    }

    private async void LoadEarlier_Click(object sender, RoutedEventArgs args) => await MovePageAsync(true);

    private async void LoadLater_Click(object sender, RoutedEventArgs args) => await MovePageAsync(false);

    private async Task MovePageAsync(bool older)
    {
        if (_paging || ChatListView.ItemsPanelRoot is not ItemsStackPanel panel)
            return;

        var index = Math.Max(0, panel.FirstVisibleIndex);
        if (ChatListView.ContainerFromIndex(index) is not ListViewItem item ||
            ChatListView.ItemFromContainer(item) is not ChatMessageViewModel row)
            return;

        _paging = true;
        _viewportFollow.PauseFollowing();
        var top = item.TransformToVisual(ChatListView).TransformPoint(default).Y;
        try
        {
            var id = string.IsNullOrWhiteSpace(row.Id) ? null : row.Id;
            var changed = older ? await ChatViewModel.LoadOlderAsync(id) : await ChatViewModel.LoadNewerAsync(id);
            if (!changed || _conversationReleased || !IsLoaded)
                return;

            var anchor = ChatViewModel.TimelineMessages.FirstOrDefault(candidate =>
                ReferenceEquals(candidate, row) || (id != null && candidate.Id == id));
            if (anchor == null)
                return;

            ChatListView.ScrollIntoView(anchor, ScrollIntoViewAlignment.Leading);
            ChatListView.UpdateLayout();
            if (ChatListView.ContainerFromItem(anchor) is ListViewItem restored && _chatScrollViewer is { } viewer)
            {
                if (InputTextBox.FocusState == FocusState.Unfocused)
                    restored.Focus(FocusState.Programmatic);

                var delta = restored.TransformToVisual(ChatListView).TransformPoint(default).Y - top;
                viewer.ChangeView(null, Math.Max(0, viewer.VerticalOffset + delta), null, true);
            }
        }
        finally
        {
            _paging = false;
        }
    }

    private async void JumpLatest_Click(object sender, RoutedEventArgs args)
    {
        if (!await ChatViewModel.JumpToLatestAsync() || !IsLoaded || _conversationReleased)
            return;

        _identityCitationId = null;
        IdentityCitation.IsOpen = false;
        _viewportFollow.FollowLatest();
        ScheduleScrollToBottom();
    }

    private async void Source_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not HyperlinkButton { Tag: ChatMessageViewModel answer } button ||
            answer.ConversationSources is not { Length: > 0 } sources || _sourceDialog != null)
            return;

        await ShowSourceAsync(button, answer, sources[0]);
    }

    private async Task ShowSourceAsync(HyperlinkButton button, ChatMessageViewModel answer, ConversationSource source)
    {
        if (!button.IsLoaded || _sourceDialog != null)
            return;

        var panel = new StackPanel { Spacing = 12, Margin = new Thickness(0, 0, 12, 0) };
        var scroll = new ScrollViewer { Content = panel, MaxHeight = 430, HorizontalScrollMode = ScrollMode.Disabled };
        var dialog = new ContentDialog
        {
            Title = "Earlier discussion",
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            CloseButtonText = answer.ConversationSources?.Length > 1 ? "Close" : "Back to answer",
            DefaultButton = ContentDialogButton.Close,
            PrimaryButtonText = "Show context",
            IsPrimaryButtonEnabled = false,
            Content = scroll
        };

        _sourceDialog = dialog;
        _sourceAnswer = answer;
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            args.Cancel = true;
            await RenderAsync(true);
        };

        // A title and date can be identical for multiple decisions. Let the user
        // read each cited message without closing the preview or losing their place.
        dialog.SecondaryButtonClick += async (_, args) =>
        {
            args.Cancel = true;
            if (answer.ConversationSources is not { Length: > 0 } choices)
                return;

            source = choices[(Array.IndexOf(choices, source) + 1) % choices.Length];
            await RenderAsync(false);
        };

        answer.PropertyChanged += AnswerChanged;
        try
        {
            var closed = dialog.ShowAsync();
            await RenderAsync(false);
            await closed;
        }
        finally
        {
            answer.PropertyChanged -= AnswerChanged;
            _sourceDialog = null;
            _sourceAnswer = null;
            if (button.IsLoaded && ReferenceEquals(button.Tag, answer))
                button.Focus(FocusState.Programmatic);
        }

        void AnswerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs change)
        {
            if (change.PropertyName != nameof(ChatMessageViewModel.ConversationSources))
                return;

            if (answer.ConversationSources?.Contains(source) != true)
                ShowUnavailableSource(panel, dialog, answer, source);
            else
                UpdateSourceNavigation(dialog, answer, source);
        }

        Task RenderAsync(bool expanded) => RenderSourceAsync(dialog, scroll, panel, answer, () => source, expanded);
    }

    private static void UpdateSourceNavigation(ContentDialog dialog, ChatMessageViewModel answer, ConversationSource source)
    {
        var multiple = answer.ConversationSources is { Length: > 1 };
        dialog.SecondaryButtonText = multiple ? "Next source" : "";
        dialog.IsSecondaryButtonEnabled = multiple;
        dialog.Title = multiple && answer.ConversationSources is { } choices
            ? $"{Array.IndexOf(choices, source) + 1} of {choices.Length} · {source.Title}"
            : source.Title;
    }

    private static void ShowUnavailableSource(StackPanel panel, ContentDialog dialog, ChatMessageViewModel answer, ConversationSource source)
    {
        panel.Children.Clear();
        dialog.Title = "Source unavailable";
        dialog.PrimaryButtonText = "";
        var hasAlternative = answer.ConversationSources?.Any(choice => choice != source) == true;
        dialog.IsSecondaryButtonEnabled = hasAlternative;
        dialog.SecondaryButtonText = hasAlternative ? "Next source" : "";
        panel.Children.Add(new TextBlock
        {
            Text = hasAlternative
                ? "This message couldn’t be loaded. You can still check the next source."
                : "This message couldn’t be loaded. Return to the answer to check the available sources.",
            TextWrapping = TextWrapping.Wrap
        });
    }

    private async Task RenderSourceAsync(ContentDialog dialog, ScrollViewer scroll, StackPanel panel,
        ChatMessageViewModel answer, Func<ConversationSource> currentSource, bool expanded)
    {
        var source = currentSource();
        dialog.IsPrimaryButtonEnabled = false;
        dialog.IsSecondaryButtonEnabled = false;
        panel.Children.Clear();
        panel.Children.Add(new TextBlock { Text = "Loading source…" });

        var page = await ChatViewModel.PreviewSourceAsync(answer, source, expanded ? 50 : 5);
        if (_sourceDialog != dialog || _conversationReleased || !IsLoaded || source != currentSource())
            return;

        if (page == null || answer.ConversationSources?.Contains(source) != true)
        {
            ShowUnavailableSource(panel, dialog, answer, source);
            return;
        }

        panel.Children.Clear();
        UpdateSourceNavigation(dialog, answer, source);
        dialog.IsPrimaryButtonEnabled = !expanded;
        dialog.PrimaryButtonText = expanded ? "" : "Show context";
        var anchor = AddSourceMessages(panel, page.Messages, source, expanded);
        if (anchor == null)
        {
            ShowUnavailableSource(panel, dialog, answer, source);
            return;
        }

        scroll.UpdateLayout();
        anchor.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0 });
    }

    private static List<ChatMessage> SourceMessages(IEnumerable<ChatMessage> messages, ConversationSource source, bool expanded)
    {
        var turn = messages.Where(message => message.Role is "user" or "assistant").ToList();
        var citation = turn.FindIndex(message => message.Id == source.MessageId);
        if (citation < 0)
            return [];

        if (expanded)
            return turn;

        // A confirmation can be meaningless without the request it answered.
        var start = citation > 0 && turn[citation].Role == "assistant" && turn[citation - 1].Role == "user"
            ? citation - 1
            : citation;
        return turn.GetRange(start, citation - start + 1);
    }

    private static TextBlock? AddSourceMessages(StackPanel panel, IEnumerable<ChatMessage> messages, ConversationSource source, bool expanded)
    {
        TextBlock? anchor = null;
        foreach (var message in SourceMessages(messages, source, expanded))
        {
            var cited = message.Id == source.MessageId;
            var label = message.Role == "user" ? "You" : "GAIA";
            var heading = new TextBlock
            {
                Text = cited ? $"{label} · Cited message" : label,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            };
            panel.Children.Add(heading);

            if (cited)
            {
                anchor = heading;
                AutomationProperties.SetName(heading, heading.Text);
                if (ChatMessageViewModel.LocalSourceTime(source) is { } timestamp)
                {
                    panel.Children.Add(new TextBlock
                    {
                        Text = timestamp.ToString("f", System.Globalization.CultureInfo.CurrentCulture),
                        Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                        TextWrapping = TextWrapping.Wrap
                    });
                }
            }

            var text = ChatContentText.CombineText(message.Content);
            panel.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(text) ? "Attachment" : text,
                IsTextSelectionEnabled = true,
                TextWrapping = TextWrapping.Wrap
            });
        }

        return anchor;
    }
}
