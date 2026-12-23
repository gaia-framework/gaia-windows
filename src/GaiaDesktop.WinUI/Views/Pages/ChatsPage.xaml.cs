using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Input;
using System;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Pages
{
    public sealed partial class ChatsPage : Page
    {
        public ChatsPageViewModel ViewModel => (ChatsPageViewModel)DataContext;
        private bool _syncing;
        private bool? _compactLayout;
        private bool _widePaneOpen = true;
        private Dialogs.MoveChatDialog? _moveDialog;

        public ChatsPage()
        {
            InitializeComponent();
            DataContext = App.Current.ServiceHost.Services.GetService<ChatsPageViewModel>();
            Loaded += ChatsPage_Loaded;
            SizeChanged += (_, args) => UpdatePaneLayout(args.NewSize.Width);
        }

        private void ChatsPage_Loaded(object sender, RoutedEventArgs e)
        {
            Loaded -= ChatsPage_Loaded;
            ViewModel.PropertyChanged += ViewModel_PropertyChanged;
            ViewModel.LoadedCommand.Execute(null);
            SyncSelectedChat();
            UpdatePaneLayout(ActualWidth);
        }

        protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
        {
            base.OnNavigatingFrom(e);
            ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
            _moveDialog?.Hide();
            ViewModel.Dispose();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            // Navigating the shell away from Chats does not navigate its nested
            // frame. Hand over the selected conversation just as Instant Chat does.
            if (ContentFrame.Content is ChatPage page) page.ReleaseConversation();
        }

        private void ChatsListView_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is not ConversationViewModel clickedChat)
            {
                return;
            }

            ViewModel.SelectedChat = clickedChat;
            SyncSelectedChat();
            ContentFrame.Navigate(typeof(ChatPage), clickedChat.ToDto());
            if (_compactLayout == true) ViewModel.IsChatsPaneOpen = false;
        }

        private void UpdatePaneLayout(double width)
        {
            if (width <= 0) return;
            var compact = width < 760;
            Grid.SetColumn(ChatContentHost, compact ? 0 : 1);
            Grid.SetColumnSpan(ChatContentHost, compact ? 2 : 1);
            splitView.DisplayMode = compact ? SplitViewDisplayMode.Overlay : SplitViewDisplayMode.Inline;
            if (_compactLayout == compact) return;
            VisualStateManager.GoToState(this, compact ? "OverlayPane" : "InlinePane", false);
            if (compact)
            {
                _widePaneOpen = ViewModel.IsChatsPaneOpen;
                if (ViewModel.SelectedChat != null) ViewModel.IsChatsPaneOpen = false;
            }
            else if (_compactLayout == true) ViewModel.IsChatsPaneOpen = _widePaneOpen;
            _compactLayout = compact;
        }

        private void ChatsListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_syncing)
                return;

            if (sender is ListView { SelectedItem: ConversationViewModel selectedChat })
            {
                if (!ReferenceEquals(ViewModel.SelectedChat, selectedChat))
                {
                    ViewModel.SelectedChat = selectedChat;
                }

                return;
            }

            SyncSelectedChat();
        }

        private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ChatsPageViewModel.ShowRecentHeading))
                SetPinnedHeight(ChatGroups.ActualHeight);

            if (e.PropertyName is nameof(ChatsPageViewModel.SelectedChat) or nameof(ChatsPageViewModel.ShowRecentHeading))
                DispatcherQueue.TryEnqueue(SyncSelectedChat);
        }

        private void ChatGroups_SizeChanged(object sender, SizeChangedEventArgs args) =>
            SetPinnedHeight(args.NewSize.Height);

        private void SetPinnedHeight(double height)
        {
            if (height <= 0)
                return;

            // Reserve space for the two headings and let both lists scroll independently.
            PinnedListView.MaxHeight = ViewModel.ShowRecentHeading
                ? Math.Max(64, (height - 96) * 0.45)
                : Math.Max(64, height - 48);
        }

        private void SyncSelectedChat()
        {
            if (_syncing || !IsLoaded)
                return;

            _syncing = true;
            try
            {
                var selected = ViewModel.SelectedChat;
                ChatsListView.SelectedItem = selected?.IsPinned == false ? selected : null;
                PinnedListView.SelectedItem = selected?.IsPinned == true ? selected : null;
            }
            finally
            {
                _syncing = false;
            }
        }

        public static string PinGlyph(bool pinned) => pinned ? "\uE77A" : "\uE718";

        private async void PinShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            args.Handled = TryPinShortcut(out var operation);
            await operation;
        }

        internal bool TryPinShortcut(out Task operation)
        {
            operation = Task.CompletedTask;
            if (FocusManager.GetFocusedElement(XamlRoot) is not FrameworkElement focused ||
                (focused.DataContext as ConversationViewModel ?? (focused as ListViewItem)?.Content as ConversationViewModel) is not { CanChangePin: true } chat ||
                !ViewModel.Chats.Contains(chat))
                return false;

            operation = ChangePinAsync(chat, FocusState.Keyboard);
            return true;
        }

        private async void PinChat_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuFlyoutItem { Tag: ConversationViewModel chat })
                await ChangePinAsync(chat);
        }

        private async Task ChangePinAsync(ConversationViewModel chat, FocusState focusState = FocusState.Programmatic)
        {
            var selected = ViewModel.SelectedChat;
            var wasPinned = chat.IsPinned;
            var movedToContent = false;

            // Rebinding a ListView can send focus to the first toolbar button. Distinguish
            // that from the user returning to the composer while the write is pending.
            void ContentFocused(object sender, RoutedEventArgs args)
            {
                if (chat.IsPinned == wasPinned)
                    movedToContent = true;
            }

            ContentFrame.GotFocus += ContentFocused;
            try
            {
                await ViewModel.TogglePinAsync(chat);
            }
            finally
            {
                ContentFrame.GotFocus -= ContentFocused;
            }

            if (!IsLoaded || !ViewModel.Chats.Contains(chat))
                return;

            SyncSelectedChat();
            if (movedToContent || ViewModel.SelectedChat != selected || !ViewModel.IsChatsPaneOpen)
                return;

            if (chat.IsPinned)
                PinnedGroup.IsExpanded = true;

            var list = chat.IsPinned ? PinnedListView : ChatsListView;
            list.ScrollIntoView(chat);
            list.UpdateLayout();
            if (list.ContainerFromItem(chat) is ListViewItem item)
                item.Focus(focusState);
        }

        private async void MoveChat_Click(object sender, RoutedEventArgs e)
        {
            if (_moveDialog != null || sender is not MenuFlyoutItem { Tag: ConversationViewModel chat }) return;
            _moveDialog = new Dialogs.MoveChatDialog(ViewModel, chat) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
            try { await _moveDialog.ShowAsync(); }
            finally { _moveDialog = null; }
        }

        private void HidePaneButton_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.IsChatsPaneOpen = !ViewModel.IsChatsPaneOpen;
        }
    }
}
