using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;

namespace GaiaDesktop.WinUI.Views.Pages
{
    public sealed partial class ChatsPage : Page
    {
        public ChatsPageViewModel ViewModel => (ChatsPageViewModel)DataContext;
        private ObservableCollection<ConversationViewModel>? _trackedChats;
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
            TrackChatsCollection(ViewModel.Chats);
            SyncSelectedChat();
            UpdatePaneLayout(ActualWidth);
        }

        protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
        {
            base.OnNavigatingFrom(e);
            ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
            TrackChatsCollection(null);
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
            if (ChatsListView.SelectedItem is ConversationViewModel selectedChat)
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
            if (e.PropertyName == nameof(ChatsPageViewModel.SelectedChat))
            {
                SyncSelectedChat();
                return;
            }

            if (e.PropertyName == nameof(ChatsPageViewModel.Chats))
            {
                TrackChatsCollection(ViewModel.Chats);
                SyncSelectedChat();
            }
        }

        private void TrackChatsCollection(ObservableCollection<ConversationViewModel>? chats)
        {
            if (_trackedChats != null)
            {
                _trackedChats.CollectionChanged -= Chats_CollectionChanged;
            }

            _trackedChats = chats;

            if (_trackedChats != null)
            {
                _trackedChats.CollectionChanged += Chats_CollectionChanged;
            }
        }

        private void Chats_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            SyncSelectedChat();
        }

        private void SyncSelectedChat()
        {
            if (ViewModel.SelectedChat == null)
            {
                ChatsListView.SelectedItem = null;
                return;
            }

            var selectedChat = ViewModel.Chats.FirstOrDefault(chat => chat.Id == ViewModel.SelectedChat.Id);
            if (!ReferenceEquals(ChatsListView.SelectedItem, selectedChat))
            {
                ChatsListView.SelectedItem = selectedChat;
            }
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
