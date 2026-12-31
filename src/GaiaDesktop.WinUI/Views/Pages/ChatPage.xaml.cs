using System;
using Windows.System;
using Windows.ApplicationModel.DataTransfer;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Extensions.DependencyInjection;
using Gaia.Sdk.Contracts.Dto;
using GaiaDesktop.Shared.Dto;
using Gaia.Sdk.Contracts.Dto.Conversations;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.Shared.ViewModels.Insights;
using Microsoft.UI.Windowing;
using Microsoft.UI.Input;
using Microsoft.UI;
using Windows.Graphics;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using Gaia.Sdk.Contracts.Models.Assistants;
using GaiaDesktop.Shared.Services.Session;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Collections.Generic;
using Gaia.Sdk.Contracts.Dto.Chat;
using Windows.Foundation;
using Windows.Media.Playback;
using Windows.UI.Core;
using GaiaDesktop.WinUI.Controls;

namespace GaiaDesktop.WinUI.Views.Pages
{
    internal sealed record DeskMailChat;

    public sealed partial class ChatPage : Page
    {
        private const string ImageType = "image";

        private async void OpenDesk(object sender, RoutedEventArgs args)
            => await GaiaDesktop.WinUI.Views.Dialogs.DeskDialog.ShowDeskAsync(this,
                (sender as FrameworkElement)?.Tag as string);

        public ChatPageViewModel ChatViewModel => (ChatPageViewModel)DataContext;
        private static GaiaDesktop.Shared.ViewModels.Companion.CompanionViewModel Companion =>
            App.Current.ServiceHost.Services.GetRequiredService<GaiaDesktop.Shared.ViewModels.Companion.CompanionViewModel>();
        private readonly IUserSessionService _userSessionService;
        private INotifyCollectionChanged? _trackedMessages;
        private bool _pendingInitialScrollToBottom;
        private readonly Dictionary<MediaPlayerElement, MediaPlayerDeliveryHandlers> _mediaDeliveryHandlers = new();
        private ChatMessagePresenter? _activeTransientMessagePresenter;
        private ScrollViewer? _chatScrollViewer;
        private readonly GaiaDesktop.Shared.Models.Chat.ChatViewportFollowPolicy _viewportFollow = new();
        private bool _scrollScheduled;
        private readonly HashSet<FrameworkElement> _toolHeaders = [];
        private object? _navigationParameter;
        private bool _isInitializingChat;
        private AppWindow? _runStatusWindow;

        private void RunStatusWindowChanged(AppWindow sender, AppWindowChangedEventArgs args) => UpdateRunStatusVisibility();

        private void UpdateRunStatusVisibility()
        {
            ChatViewModel.IsRunStatusViewVisible = IsLoaded && _runStatusWindow?.IsVisible == true
                && _runStatusWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Minimized };
        }

        private void Delegate_Click(object sender, RoutedEventArgs args)
        {
            if (ChatViewModel.GetDelegationOrigin() is { } origin)
                ActivityVisit.Open(origin);
        }

        private void OpenIdentity_Click(object sender, RoutedEventArgs args)
        {
            var assistantId = ChatViewModel.IsAssistantChat ? ChatViewModel.CurrentConversation.AssistantId : null;
            IdentityPageVisit.Open(assistantId, ChatViewModel.IdentityName, ChatViewModel.CurrentConversation?.ProjectId);
        }

        private async void OpenSubagentDetails_Click(object sender, RoutedEventArgs args)
        {
            var activity = (sender as FrameworkElement)?.DataContext as GaiaDesktop.Shared.ViewModels.Subagents.SubagentActivityMessageViewModel;
            if (!ChatViewModel.HasConversationSubagents) return;
            var parents = ChatViewModel.SubagentTaskGroups.Select(group => group.Team)
                .OfType<GaiaDesktop.Shared.ViewModels.Subagents.TeamParent>().ToList();
            var parentId = activity?.ParentRunId;
            var focus = activity?.Workers.Select(worker => worker.Id).ToHashSet();
            var openTeam = activity?.Team != null || (activity == null && parents.Count > 0);
            var conversation = ChatViewModel.CurrentConversation.Id;

            if (!openTeam)
            {
                await ShowWorkersAsync(parentId, focus, openTeam, null);
                return;
            }

            using var team = new Dialogs.AgentTeamDialog(parents, parentId, ChatViewModel.ConversationSubagents,
                canInspectRuns: ChatViewModel.Inspector is { Valid: true })
            { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
            while (HasCurrentTeam(conversation))
            {
                await ShowTeamAsync(team, conversation);
                if (!IsLoaded || conversation != ChatViewModel.CurrentConversation.Id) return;
                if (team.InspectionId is { } inspectionId && ChatViewModel.Inspector is { Valid: true } inspector)
                {
                    await inspector.OpenAsync(inspectionId);
                    return;
                }
                if (FindConversationWorker(team.WorkerId) is not { } workerId) return;
                parentId = team.ParentRunId;
                focus = [workerId];
                if (!await ShowWorkersAsync(parentId, focus, openTeam, team.ChildRunId)) return;
            }
        }

        private async Task ShowTeamAsync(Dialogs.AgentTeamDialog team, string? conversation)
        {
            RoutedEventHandler closeTeam = (_, _) => team.Hide();
            void CheckParent(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args)
            {
                if (conversation != ChatViewModel.CurrentConversation.Id || ChatViewModel.SubagentTaskGroups.Count == 0) team.Hide();
            }

            Unloaded += closeTeam;
            ChatViewModel.SubagentTaskGroups.CollectionChanged += CheckParent;
            try
            {
                await team.ShowAsync();
            }
            finally
            {
                Unloaded -= closeTeam;
                ChatViewModel.SubagentTaskGroups.CollectionChanged -= CheckParent;
            }
        }

        private async Task<bool> ShowWorkersAsync(string? parentId, HashSet<string>? focus, bool openTeam, string? assignmentId)
        {
            if (ChatViewModel.ConversationSubagents.Count == 0) return false;
            var dialog = new Dialogs.SubagentDetailsDialog(ChatViewModel.ConversationSubagents,
                (DataTemplateSelector)Resources["ChatMessageTemplateSelector"], conversationOverview: true,
                inspectionParentRunId: parentId, focusedWorkerIds: focus, teamInspection: openTeam, initialAssignment: assignmentId)
            { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
            RoutedEventHandler closeOnUnload = (_, _) => dialog.Hide();
            Unloaded += closeOnUnload;
            try
            {
                return await dialog.ShowAsync() == ContentDialogResult.Primary;
            }
            finally
            {
                Unloaded -= closeOnUnload;
                dialog.EndInspection();
            }
        }

        private bool HasCurrentTeam(string? conversation) =>
            IsLoaded && conversation == ChatViewModel.CurrentConversation.Id && ChatViewModel.SubagentTaskGroups.Count > 0;

        private string? FindConversationWorker(string? workerId) =>
            ChatViewModel.ConversationSubagents.FirstOrDefault(item => item.Id == workerId)?.Id;

        private void InteractiveLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is InteractiveAnswerView view) view.Connect(ChatViewModel);
        }

        private void ToolHeaderLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement header)
            {
                _toolHeaders.Add(header);
                header.Visibility = ChatViewModel.ShowToolInvocations ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void ToolHeaderUnloaded(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement header) _toolHeaders.Remove(header);
        }

        private sealed record MediaPlayerDeliveryHandlers(
            TypedEventHandler<MediaPlayer, MediaPlayerFailedEventArgs> Failed,
            TypedEventHandler<MediaPlayer, object> Opened);

        public ChatPage()
        {
            this.InitializeComponent();

            this.DataContext =
                App.Current.ServiceHost.Services.GetRequiredService<ChatPageViewModel>();
            _userSessionService = App.Current.ServiceHost.Services.GetRequiredService<IUserSessionService>();
            ChatViewModel.PropertyChanged += ChatViewModel_PropertyChanged;
            TrackMessagesCollection(ChatViewModel.TimelineMessages);

            PointerPressed += ChatPage_PointerPressed;
            KeyDown += ChatPage_KeyDown;
            GotFocus += ChatPage_GotFocus;
            Loaded += RunStatusPageLoaded;
            Loaded += ActivateInspection;
            Unloaded += DeactivateInspection;
            Unloaded += RunStatusPageUnloaded;
        }

        private void RunStatusPageLoaded(object sender, RoutedEventArgs args)
        {
            UpdateCodingBar();
            _runStatusWindow = App.MainWindow?.AppWindow;
            if (App.MainWindow != null)
                App.MainWindow.Activated += ActivationChanged;
            if (_runStatusWindow != null) _runStatusWindow.Changed += RunStatusWindowChanged;
            UpdateRunStatusVisibility();
            AttachChatScrollViewer();
            if (_pendingInitialScrollToBottom) ScheduleScrollToBottom();
        }

        private void RunStatusPageUnloaded(object sender, RoutedEventArgs args)
        {
            ChatViewModel.IsRunStatusViewVisible = false;
            if (_runStatusWindow != null) _runStatusWindow.Changed -= RunStatusWindowChanged;
            _runStatusWindow = null;
            if (App.MainWindow != null)
                App.MainWindow.Activated -= ActivationChanged;
            EndHistoryView();
        }

        private void ChatPage_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            _userSessionService.ReportInteraction();
            if (_activeTransientMessagePresenter != null
                && e.OriginalSource is DependencyObject source
                && !ReferenceEquals(source, _activeTransientMessagePresenter)
                && !ReferenceEquals(FindParent<ChatMessagePresenter>(source), _activeTransientMessagePresenter))
            {
                DismissTransientMessageActions();
            }
        }

        private void ChatPage_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            _userSessionService.ReportInteraction();
            if (e.Key == VirtualKey.Escape && ChatViewModel.Inspector is { IsOpen: true } inspector)
            {
                inspector.Close();
                e.Handled = true;
            }
        }

        private void ChatPage_GotFocus(object sender, RoutedEventArgs e)
        {
            _userSessionService.ReportInteraction();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            ReleaseConversation();
        }

        private bool _conversationReleased;

        internal void ReleaseConversation()
        {
            if (_conversationReleased) return;
            _conversationReleased = true;
            CodingBar.Close();
            EndHistoryView();
            if (Companion.Detach(ChatViewModel))
            {
                ChatViewModel.IsRunStatusViewVisible = false;
                _userSessionService.SetActiveConversation(null);
            }
            else ChatViewModel.Dispose();

            ChatViewModel.PropertyChanged -= ChatViewModel_PropertyChanged;
            _toolHeaders.Clear();
            TrackMessagesCollection(null);
            PointerPressed -= ChatPage_PointerPressed;
            KeyDown -= ChatPage_KeyDown;
            GotFocus -= ChatPage_GotFocus;
            DetachMediaFailureHandlers();
            DetachChatScrollViewer();
            DismissTransientMessageActions();
        }

        private async void ChatImageDeliveryFailed(object sender, ExceptionRoutedEventArgs e)
        {
            if (sender is FrameworkElement { IsLoaded: true, DataContext: MessageContentItem { Type: ImageType } item } element)
            {
                await RetryMediaDeliveryAsync(element, item);
            }
        }

        private async System.Threading.Tasks.Task RetryMediaDeliveryAsync(FrameworkElement element, MessageContentItem item)
        {
            var indicator = FindLoadingIndicator(element);
            indicator?.Start();
            var refreshed = await ChatViewModel.RefreshMediaAfterDeliveryFailureAsync(item);
            // A recycled control now belongs to another image and must not inherit this failure.
            if (ReferenceEquals(element.DataContext, item) && !refreshed && element.IsLoaded) indicator?.Fail();
        }

        private void ChatImageDeliveryOpened(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { IsLoaded: true, DataContext: MessageContentItem { Type: ImageType } item })
            {
                FindLoadingIndicator(sender)?.Complete();
                ChatViewModel.MarkMediaDeliverySucceeded(item);
            }
        }

        private static MediaLoadingIndicator? FindLoadingIndicator(object sender)
            => sender is FrameworkElement { Parent: Panel panel }
                ? panel.Children.OfType<MediaLoadingIndicator>().FirstOrDefault() : null;

        private void ImageUseForEdit(object? sender, MessageContentItem image)
        {
            if (!ChatViewModel.UseImageForEdit(image)) return;
            // Let the originating ListView's pointer/focus handling and tray layout finish first.
            // Otherwise it can reclaim focus immediately after this button's Click handler.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (IsLoaded && ChatViewModel.HasSavedImageReferences) InputTextBox.Focus(FocusState.Programmatic);
            });
        }

        private async void RecordChatAudio(object sender, RoutedEventArgs args)
        {
            var model = ChatViewModel;
            var conversation = model.CurrentConversation;
            if (!model.SupportsAudio || model.IsRecording || !model.TryGetRecordingLimits(out var limits)) return;
            await using var dialog = new Dialogs.ChatAudioRecordingDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                InputLimits = limits,
            };
            void CloseRecorder(object page, RoutedEventArgs e) => dialog.Hide();
            Unloaded += CloseRecorder;
            string? path = null;
            bool attached = false;
            try
            {
                path = await dialog.CaptureAsync();
                if (path != null && IsLoaded && ReferenceEquals(model, ChatViewModel) && ReferenceEquals(conversation, model.CurrentConversation))
                    attached = await model.AddDraftFilesAsync(new[] { path });
            }
            catch (Exception ex)
            {
                if (IsLoaded) App.Current.ServiceHost.Services.GetRequiredService<IInAppNotificationService>()
                    .Display(ex is InvalidOperationException ? ex.Message : "Could not attach the recording.");
            }
            finally
            {
                Unloaded -= CloseRecorder;
                if (!attached && path != null)
                {
                    try
                    {
                        var unused = await Windows.Storage.StorageFile.GetFileFromApplicationUriAsync(new Uri(path));
                        await unused.DeleteAsync();
                    }
                    catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
                    {
                        // Windows also reclaims files in the per-app temporary folder.
                    }
                }
            }
        }

        private void RemoveMediaAttachment(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: GaiaDesktop.Shared.ViewModels.Pages.ChatPageViewModel.MediaUpload clip })
                ChatViewModel.RemoveDraftUpload(clip.Source);
        }

        private void RemovePhoto(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: string source })
                ChatViewModel.RemoveDraftUpload(source);
        }

        private void RemoveSavedImage(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: MessageContentItem image }) ChatViewModel.RemoveSavedImage(image);
        }

        private async void PaintSelectedImage(object sender, RoutedEventArgs e)
        {
            var viewModel = ChatViewModel;
            var editor = viewModel.PaintEditor;
            var sourceId = viewModel.SavedImageReferences.FirstOrDefault()?.MediaId;
            if (sourceId == null || editor == null) return;
            using var dialog = new Dialogs.PaintedAreaDialog(
                App.Current.ServiceHost.Services.GetRequiredService<GaiaDesktop.Shared.Services.Media.IMediaImageService>(),
                sourceId, editor.Id, editor.Provider == "openai", viewModel.MaxPaintedPixels, viewModel.PaintedArea)
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme
            };
            RoutedEventHandler onUnload = (_, _) => dialog.Hide();
            Unloaded += onUnload;
            try
            {
                if (await dialog.ShowAsync() == ContentDialogResult.Primary && dialog.Selection != null && IsLoaded
                    && ReferenceEquals(viewModel, ChatViewModel))
                    viewModel.SetPaintedArea(dialog.Selection);
            }
            finally
            {
                Unloaded -= onUnload;
            }
        }

        private void ClearPaintedSelection(object sender, RoutedEventArgs e) => ChatViewModel.SetPaintedArea(null);

        private void PaintEditorChanged(object sender, SelectionChangedEventArgs e)
        {
            if (sender is ComboBox { SelectedItem: Gaia.Sdk.Contracts.Models.Image.ImageEditingModel editor })
                ChatViewModel.ChangePaintEditor(editor.Id);
        }

        private async void ChooseSavedImages(object sender, RoutedEventArgs e)
        {
            using var lifetime = new System.Threading.CancellationTokenSource();
            var picker = new ListView
            {
                ItemTemplate = (DataTemplate)Application.Current.Resources["LibraryReferenceTemplate"],
                SelectionMode = ListViewSelectionMode.Multiple,
            };
            var images = new System.Collections.ObjectModel.ObservableCollection<Gaia.Sdk.Contracts.Dto.Media.MediaDto>();
            picker.ItemsSource = images;
            var more = new Button { Content = "Load more images", Visibility = Visibility.Collapsed };
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var layout = new Grid { RowSpacing = 6 };
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(picker, 1);
            Grid.SetRow(more, 2);
            layout.Children.Add(status);
            layout.Children.Add(picker);
            layout.Children.Add(more);
            var dialog = new ContentDialog
            {
                Title = "Choose saved images", PrimaryButtonText = "Attach", CloseButtonText = "Cancel", Content = layout,
                XamlRoot = XamlRoot, RequestedTheme = ActualTheme, IsPrimaryButtonEnabled = false,
            };
            Common.Behaviors.DialogViewportBehavior.SetContentWidth(dialog, 440);
            Common.Behaviors.DialogViewportBehavior.SetContentHeight(dialog, 420);
            string? cursor = null;
            var pickerToken = lifetime.Token;
            async Task LoadPage()
            {
                if (!pickerToken.IsCancellationRequested)
                    cursor = await LoadSavedImagesAsync(images, more, status, cursor, pickerToken);
            }

            picker.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = picker.SelectedItems.Count > 0;
            dialog.Opened += async (_, _) => await LoadPage();
            more.Click += async (_, _) => await LoadPage();
            void ClosePicker(object page, RoutedEventArgs args) => dialog.Hide();
            Unloaded += ClosePicker;
            ContentDialogResult result;
            try
            {
                result = await dialog.ShowAsync();
            }
            finally
            {
                Unloaded -= ClosePicker;
                await lifetime.CancelAsync();
            }

            if (!IsLoaded || result != ContentDialogResult.Primary) return;
            foreach (var image in picker.SelectedItems.OfType<Gaia.Sdk.Contracts.Dto.Media.MediaDto>())
                ImageUseForEdit(sender, new MessageContentItem { Type = ImageType, MediaId = image.Id, FileName = image.FileName,
                    MimeType = image.MimeType, FileSize = image.FileSize });
        }

        private static async Task<string?> LoadSavedImagesAsync(ObservableCollection<Gaia.Sdk.Contracts.Dto.Media.MediaDto> images,
            Button more, TextBlock status, string? cursor, System.Threading.CancellationToken token)
        {
            more.IsEnabled = false;
            try
            {
                var page = await App.Current.ServiceHost.Services.GetRequiredService<GaiaDesktop.Shared.Services.Media.IMediaService>()
                    .ListAsync(new() { Type = ImageType, Cursor = cursor, Limit = 100 }, token);
                if (token.IsCancellationRequested) return cursor;
                foreach (var image in page.Items) images.Add(image);
                cursor = page.NextCursor;
                more.Visibility = cursor == null ? Visibility.Collapsed : Visibility.Visible;
                status.Text = images.Count == 0 ? "No saved images." : "";
            }
            catch (Exception)
            {
                if (!token.IsCancellationRequested) status.Text = "Could not load saved images.";
            }
            finally
            {
                more.IsEnabled = true;
            }

            return cursor;
        }

        private async void ImageToolSettings(object sender, RoutedEventArgs e)
        {
            if (sender is not Control button) return;
            button.IsEnabled = false;
            try { await new Dialogs.ImageToolsDialog { XamlRoot = XamlRoot, RequestedTheme = ActualTheme }.ShowAsync(); }
            finally { button.IsEnabled = true; }
        }

        private void ChatMediaPlayerLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is not MediaPlayerElement
                {
                    DataContext: MessageContentItem item,
                    Tag: string expectedType,
                } element
                || item.Type != expectedType
                || _mediaDeliveryHandlers.ContainsKey(element)) return;
            TypedEventHandler<MediaPlayer, MediaPlayerFailedEventArgs> failedHandler = (player, _) =>
            {
                var source = player.Source;
                DispatcherQueue.TryEnqueue(async () =>
                {
                    if (element.IsLoaded && ReferenceEquals(element.MediaPlayer, player)
                        && ReferenceEquals(player.Source, source)
                        && element.DataContext is MessageContentItem currentItem
                        && element.Tag is string currentExpectedType
                        && currentItem.Type == currentExpectedType)
                    {
                        await RetryMediaDeliveryAsync(element, currentItem);
                    }
                });
            };
            TypedEventHandler<MediaPlayer, object> openedHandler = (player, _) =>
            {
                var source = player.Source;
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (element.IsLoaded && ReferenceEquals(element.MediaPlayer, player)
                        && ReferenceEquals(player.Source, source)
                        && element.DataContext is MessageContentItem currentItem
                        && element.Tag is string currentExpectedType
                        && currentItem.Type == currentExpectedType)
                    {
                        FindLoadingIndicator(element)?.Complete();
                        ChatViewModel.MarkMediaDeliverySucceeded(currentItem);
                    }
                });
            };
            _mediaDeliveryHandlers[element] = new MediaPlayerDeliveryHandlers(failedHandler, openedHandler);
            element.MediaPlayer.MediaFailed += failedHandler;
            element.MediaPlayer.MediaOpened += openedHandler;
            // A cached source can become ready before the element joins the visual tree.
            if (element.MediaPlayer.PlaybackSession.PlaybackState is MediaPlaybackState.Playing or MediaPlaybackState.Paused)
                FindLoadingIndicator(element)?.Complete();
            // A missing Source can be a pending binding/delivery lookup, not a failed read.
            // Keep the loading state until MediaOpened or MediaFailed establishes the outcome.
        }

        private void ChatMediaPlayerUnloaded(object sender, RoutedEventArgs e)
        {
            if (sender is not MediaPlayerElement element
                || !_mediaDeliveryHandlers.Remove(element, out var handlers)) return;
            element.MediaPlayer.MediaFailed -= handlers.Failed;
            element.MediaPlayer.MediaOpened -= handlers.Opened;
        }

        public static bool IsAnswerText(string type) => type == "text";

        private async void MarkdownLinkInvoked(object? sender, MarkdownLinkInvokedEventArgs args)
        {
            try
            {
                if (await Launcher.LaunchUriAsync(args.Uri))
                    return;
            }
            catch (Exception)
            {
                // The shell can reject a link when its registered handler is unavailable.
            }

            App.Current.ServiceHost.Services.GetRequiredService<IInAppNotificationService>()
                .Display("This link could not be opened.");
        }

        private async void PlayUserMedia(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button) return;

            var item = button.DataContext switch
            {
                ChatPageViewModel.MediaUpload clip => new MessageContentItem { Type = clip.Kind, Url = clip.Source },
                MessageContentItem media => media,
                _ => null,
            };
            if (item?.Type is not ("audio" or "video")) return;
            button.IsEnabled = false;
            try
            {
                using var dialog = await OpenUserMediaAsync(item);
                if (!IsLoaded) return;
                dialog.XamlRoot = XamlRoot;
                dialog.RequestedTheme = ActualTheme;
                await dialog.ShowAsync();
            }
            catch (Exception)
            {
                var hint = button.DataContext is ChatPageViewModel.MediaUpload
                    ? "Try selecting the file again."
                    : "Reopen the conversation to load the saved copy.";
                App.Current.ServiceHost.Services.GetRequiredService<IInAppNotificationService>()
                    .Display($"Could not open this {item.Type}. {hint}");
            }
            finally { button.IsEnabled = true; }
        }

        private static async Task<Dialogs.MediaPlaybackDialog> OpenUserMediaAsync(MessageContentItem item)
        {
            bool audio = item.Type == "audio";
            if (!string.IsNullOrWhiteSpace(item.MediaId))
                return new(new Gaia.Sdk.Contracts.Dto.Media.MediaDto { Id = item.MediaId, Type = item.Type });
            if (item.Url?.StartsWith("data:", StringComparison.OrdinalIgnoreCase) == true)
                return Dialogs.MediaPlaybackDialog.FromDataUrl(item.Url, audio);
            if (item.DeliveryUri is { Scheme: "https" or "http", UserInfo.Length: 0 } remote)
                return new(remote, audio);
            if (item.DeliveryUri is not { Scheme: "ms-appdata", AbsolutePath: var path } uri
                || !path.StartsWith("/temp/", StringComparison.OrdinalIgnoreCase)
                || GaiaDesktop.Shared.Services.Files.ChatMediaAttachment.Kind(path) != item.Type)
                throw new InvalidOperationException("No playable media attachment.");
            return new(await Windows.Storage.StorageFile.GetFileFromApplicationUriAsync(uri), audio);
        }

        private async void ChatDocumentClick(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { DataContext: MessageContentItem item }) return;
            var uri = await ChatViewModel.GetFreshMediaUriAsync(item);
            if (uri != null) await Launcher.LaunchUriAsync(uri);
        }

        private void DetachMediaFailureHandlers()
        {
            foreach (var (element, handlers) in _mediaDeliveryHandlers)
            {
                element.MediaPlayer.MediaFailed -= handlers.Failed;
                element.MediaPlayer.MediaOpened -= handlers.Opened;
            }
            _mediaDeliveryHandlers.Clear();
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            _identityCitationId = (e.Parameter as IdentitySourceTarget)?.MessageId;
            _fromInsights = e.Parameter is IdentitySourceTarget { FromInsights: true };
            _navigationParameter = e.Parameter is IdentitySourceTarget target ? target.Conversation : e.Parameter;
            var conversationId = _navigationParameter switch
            {
                ConversationDto conversation => conversation.Id,
                GaiaDesktop.Shared.Models.Chat.ComputerChatTarget computer => computer.ConversationId,
                _ => null
            };
            var held = Companion.Restore(conversationId);
            if (held != null)
            {
                _pendingInitialScrollToBottom = _identityCitationId is null;
                if (_pendingInitialScrollToBottom) _viewportFollow.FollowLatest();
                ChatViewModel.PropertyChanged -= ChatViewModel_PropertyChanged;
                TrackMessagesCollection(null);
                ChatViewModel.Dispose();
                DataContext = held;
                held.PropertyChanged += ChatViewModel_PropertyChanged;
                TrackMessagesCollection(held.TimelineMessages);
                _userSessionService.SetActiveConversation(conversationId);
                Bindings.Update();
            }
            Companion.Attach(ChatViewModel);
            ChatViewModel.IsActiveViewModel = true;
            if (held != null)
            {
                if (_navigationParameter is GaiaDesktop.Shared.Models.Chat.ComputerChatTarget selected)
                    held.SetComputerTarget(selected);
                AttachChatScrollViewer();
                if (_identityCitationId is { } id) RevealIdentityCitation(id);
                else ScheduleScrollToBottom();
                return;
            }
            await LoadChatPageAsync();
        }

        private string? _identityCitationId;
        private bool _fromInsights;

        private void OnReturnToIdentity(object sender, RoutedEventArgs e)
        {
            if (Frame.CanGoBack) Frame.GoBack();
        }

        private void RevealIdentityCitation(string id)
        {
            var cited = ChatViewModel.TimelineMessages.FirstOrDefault(message => message.Id == id);
            IdentityCitation.Title = _fromInsights ? "Insight evidence" : "Identity source";
            ReturnToCitation.Content = _fromInsights ? "Return to Insights" : "Return to identity";
            IdentityCitation.IsOpen = true;
            if (cited is null)
            {
                IdentityCitation.Message = "The cited message is no longer available in this conversation.";
                return;
            }
            cited.IsIdentityCitation = true;
            IdentityCitation.Message = _fromInsights ? "Showing the message cited by this insight."
                : "Showing the message cited by this journal entry.";
            _pendingInitialScrollToBottom = false;
            _viewportFollow.PauseFollowing();
            ChatListView.ScrollIntoView(cited, ScrollIntoViewAlignment.Leading);
            ChatListView.UpdateLayout();
            if (ChatListView.ContainerFromItem(cited) is ListViewItem item) item.Focus(FocusState.Programmatic);
        }

        private async void RetryConversationLoad_Click(object sender, RoutedEventArgs e)
        {
            await LoadChatPageAsync();
        }

        private async Task LoadChatPageAsync()
        {
            if (_isInitializingChat || !ChatViewModel.IsActiveViewModel) return;

            _isInitializingChat = true;
            ConversationLoadError.IsOpen = false;
            var showLoading = _navigationParameter is ConversationDto;
            ConversationLoadingPanel.Visibility = showLoading ? Visibility.Visible : Visibility.Collapsed;
            ConversationLoadingRing.IsActive = showLoading;
            ChatListView.Opacity = 0;
            ChatListView.IsEnabled = false;
            ComposerHost.IsEnabled = false;
            ChatCommands.IsEnabled = false;

            try
            {
                await InitializeChatPageAsync();
            }
            catch (Exception) when (_navigationParameter is InsightDiscussion)
            {
                if (!ChatViewModel.IsActiveViewModel) return;
                ConversationLoadError.Message = "GAIA couldn’t verify the current insight and destination. Reopen Insights or try again.";
                ConversationLoadError.IsOpen = true;
            }
            catch (Exception exception)
            {
                if (!ChatViewModel.IsActiveViewModel) return;

                App.Current.ServiceHost.Services.GetRequiredService<ILoggerService>()
                    .Error(exception, "Unable to open the chat page.");
                ConversationLoadError.IsOpen = true;
            }
            finally
            {
                FinishChatLoad();
            }
        }

        private void FinishChatLoad()
        {
            _isInitializingChat = false;
            UpdateCodingBar();
            ConversationLoadingRing.IsActive = false;
            ConversationLoadingPanel.Visibility = Visibility.Collapsed;
            if (ChatViewModel.IsActiveViewModel && !ConversationLoadError.IsOpen)
            {
                ChatListView.Opacity = 1;
                ChatListView.IsEnabled = true;
                ComposerHost.IsEnabled = true;
                ChatCommands.IsEnabled = true;
                AttachChatScrollViewer();
                if (_identityCitationId is { } id) RevealIdentityCitation(id);
                else ScheduleScrollToBottom();
                if (_navigationParameter is MessageContentItem { HasSavedImage: true } or InsightDiscussion or DeskMailChat)
                {
                    InputTextBox.Focus(FocusState.Programmatic);
                    if (_navigationParameter is DeskMailChat)
                        InputTextBox.Select(InputTextBox.Text.Length, 0);
                }
            }
        }

        private async Task InitializeChatPageAsync()
        {
            _pendingInitialScrollToBottom = _identityCitationId is null;
            if (_identityCitationId is null) _viewportFollow.FollowLatest();
            else _viewportFollow.PauseFollowing();
            try
            {
                await ChatViewModel.RefreshModelCapabilitiesAsync();
                if (!ChatViewModel.IsActiveViewModel) return;
                var capabilities = await App.Current.ServiceHost.Services.GetRequiredService<GaiaDesktop.Shared.Services.Image.IImageCapabilitiesService>().GetEditingCapabilitiesAsync();
                if (!ChatViewModel.IsActiveViewModel) return;
                ChatViewModel.ApplyImageCapabilities(capabilities);
            }
            catch (Exception)
            {
                if (!ChatViewModel.IsActiveViewModel) return;
                ChatViewModel.ApplyImageCapabilities(null, failed: true);
            }

            if (!ChatViewModel.IsActiveViewModel) return;

            _ = ChatViewModel.DiscoverInteractiveAsync();
            ChatViewModel.SetComputerTarget(null);
            ToolTipService.SetToolTip(ComputerActionsButton, "Computer options");
            await OpenChatDestinationAsync();
        }

        private async Task OpenChatDestinationAsync()
        {
            switch (_navigationParameter)
            {
                case DeskMailChat:
                    await ChatViewModel.InitializeDeskMailChatAsync();
                    break;
                case InsightDiscussion discussion:
                    if (!await ChatViewModel.InitializeDiscussionAsync(discussion) && ChatViewModel.IsActiveViewModel)
                    {
                        ConversationLoadError.Message = "Reopen Insights to review the current update and destination.";
                        ConversationLoadError.IsOpen = true;
                    }
                    break;
                case GaiaDesktop.Shared.Models.Chat.ComputerChatTarget target:
                    await InitializeComputerChatAsync(target);
                    break;
                case MessageContentItem { HasSavedImage: true } image:
                    await ChatViewModel.InitializeInstantChat(isolatedDraft: true, isolatedDraftId: image.MediaId);
                    ChatViewModel.UseImageForEdit(image);
                    break;
                case Assistant assistant:
                    // assistant was selected to chat with from assistants page
                    ChatViewModel.InitializeChat(assistant);
                    break;
                case ConversationDto conversation:
                    // Conversation was selected from the chat list or new convo was created
                    // Note: Can be either a normal chat or a chat with an assistant
                    ChatViewModel.InitializeChat(conversation);
                    await ChatViewModel.LoadMessages(recoverInBackground: true, aroundMessageId: _identityCitationId);
                    if (_identityCitationId == null)
                        ScheduleScrollToBottom();
                    break;
                case PromptDto promptDto:
                    await ChatViewModel.InitializeInstantChat(promptDto);
                    ScheduleScrollToBottom();
                    break;
                default:
                    // Instant chat selected, creates with default settings
                    await ChatViewModel.InitializeInstantChat();
                    ScheduleScrollToBottom();
                    break;
            }
        }

        private async Task InitializeComputerChatAsync(GaiaDesktop.Shared.Models.Chat.ComputerChatTarget target)
        {
            if (target.ConversationId is { } conversationId)
            {
                var client = App.Current.ServiceHost.Services.GetRequiredService<Gaia.Sdk.Conversations.IConversationsClient>();
                var saved = await client.GetConversationByIdAsync(conversationId);
                if (saved is null || !ChatViewModel.IsActiveViewModel) return;

                ChatViewModel.InitializeChat(ConversationDto.FromConversation(saved));
                await ChatViewModel.LoadMessages(recoverInBackground: true);
            }
            else
            {
                await ChatViewModel.InitializeInstantChat();
            }
            if (ChatViewModel.IsActiveViewModel)
            {
                ChatViewModel.SetComputerTarget(target);
                ToolTipService.SetToolTip(ComputerActionsButton, "Computer options · Computer selected");
            }
        }

        private async void PickComputer_Click(object sender, RoutedEventArgs e)
        {
            var conversation = ChatViewModel.CurrentConversation?.Id;
            if (string.IsNullOrWhiteSpace(conversation)) conversation = null;
            ComputerPickerItem.IsEnabled = false;
            try
            {
                var services = App.Current.ServiceHost.Services;
                var client = services.GetRequiredService<Gaia.Sdk.Computers.ComputersClient>();
                var (page, computers) = await ReadComputerChoicesAsync(client, conversation);
                if (!ChatViewModel.IsActiveViewModel) return;

                var choices = CreateComputerList(page, computers, conversation);
                var dialog = new ContentDialog
                {
                    Title = "Run tools on", Content = choices, PrimaryButtonText = "Select",
                    CloseButtonText = "Cancel", XamlRoot = XamlRoot, RequestedTheme = ActualTheme,
                };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary || !ChatViewModel.IsActiveViewModel) return;
                var option = (ListViewItem)choices.SelectedItem;
                var id = (string?)option.Tag;
                if (conversation is not null) await client.SetPreferenceAsync(id, conversation);
                if (!ChatViewModel.IsActiveViewModel) return;
                ChatViewModel.SetComputerTarget(new(conversation, id));
                var selected = computers.FirstOrDefault(item => item.Id == id)?.Name;
                ToolTipService.SetToolTip(ComputerActionsButton,
                    selected is null ? "Computer options" : $"Computer options · {selected}");
            }
            catch (Exception)
            {
                if (ChatViewModel.IsActiveViewModel)
                {
                    var error = new ContentDialog
                    {
                        Title = "Computer selection unavailable", CloseButtonText = "Close", XamlRoot = XamlRoot, RequestedTheme = ActualTheme,
                        Content = "The current server did not complete the Computer request.",
                    };
                    await error.ShowAsync();
                }
            }
            finally
            {
                ComputerPickerItem.IsEnabled = true;
            }
        }

        private ListView CreateComputerList(Gaia.Sdk.Computers.ComputerInventory page,
            List<Gaia.Sdk.Computers.Computer> computers, string? conversation)
        {
            var options = new List<ListViewItem>
            {
                ComputerChoice(
                    page.DefaultComputerId is null ? "Installation default" : "Account default",
                    computers.FirstOrDefault(item => item.Id == page.DefaultComputerId)?.Name,
                    null),
            };
            foreach (var computer in computers.DistinctBy(item => item.Id))
            {
                var resources = computer.Resources;
                var description = resources is null ? null :
                    $"{resources.WorkspaceCpuMillis / 1000d:g} vCPU · {resources.WorkspaceMemoryBytes / (1024 * 1024)} MiB per workspace";
                options.Add(ComputerChoice(computer.Name, description, computer.Id));
            }
            var current = ChatViewModel.ComputerTarget;
            var selectedId = current is not null && current.ConversationId == conversation
                ? current.ComputerId : page.ConversationComputerId;
            var choices = new ListView
            {
                ItemsSource = options, MinWidth = 240, MaxHeight = 320, SelectionMode = ListViewSelectionMode.Single,
            };
            choices.SelectedItem = options.FirstOrDefault(item => (string?)item.Tag == selectedId) ?? options[0];
            return choices;
        }

        private static async Task<(Gaia.Sdk.Computers.ComputerInventory Page, List<Gaia.Sdk.Computers.Computer> Computers)> ReadComputerChoicesAsync(
            Gaia.Sdk.Computers.ComputersClient client, string? conversation)
        {
            var page = await client.ListAsync(conversation);
            var computers = page.Computers.Where(item => item.CanSelect).ToList();
            var cursor = page.NextCursor;
            var seen = new HashSet<string>();
            while (cursor is not null && seen.Add(cursor))
            {
                var next = await client.ListAsync(conversation, cursor);
                computers.AddRange(next.Computers.Where(item => item.CanSelect));
                cursor = next.NextCursor;
            }

            return (page, computers);
        }

        private static ListViewItem ComputerChoice(string title, string? detail, string? id)
        {
            var row = new StackPanel { Spacing = 2, Margin = new Thickness(0, 6, 0, 6) };
            row.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap });
            if (detail is not null)
            {
                row.Children.Add(new TextBlock
                {
                    Text = detail, FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap,
                });
            }

            return new ListViewItem { Content = row, Tag = id };
        }

        private async void OpenWorkspaceDesktop_Click(object sender, RoutedEventArgs e)
        {
            if (ChatViewModel.CurrentConversation?.Id is not { Length: > 0 } conversation)
            {
                await ShowDesktopNoticeAsync("Start a desktop workspace in this chat to open it here.");
                return;
            }

            WorkspaceDesktopItem.IsEnabled = false;
            try
            {
                var client = App.Current.ServiceHost.Services.GetRequiredService<Gaia.Sdk.Computers.ComputersClient>();
                var target = ChatViewModel.ComputerTarget;
                var selected = target?.ConversationId == conversation ? target.ComputerId : null;
                var desktop = await client.FindDesktopAsync(conversation, selected);
                if (!ChatViewModel.IsActiveViewModel || ChatViewModel.CurrentConversation?.Id != conversation) return;
                if (desktop is not null)
                {
                    using var dialog = new GaiaDesktop.WinUI.Views.Dialogs.ComputerDesktopDialog(desktop) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
                    await dialog.ShowAsync();
                    return;
                }
                await ShowDesktopNoticeAsync("No live desktop in this chat.");
            }
            catch (Exception)
            {
                await ShowDesktopNoticeAsync("The desktop could not be opened.");
            }
            finally
            {
                WorkspaceDesktopItem.IsEnabled = true;
            }
        }

        private async Task ShowDesktopNoticeAsync(string message)
        {
            if (!ChatViewModel.IsActiveViewModel) return;

            var dialog = new ContentDialog
            {
                Title = "Computer desktop",
                Content = message,
                CloseButtonText = "Close",
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
            };
            await dialog.ShowAsync();
        }

        private async void PiPButton_Click(object sender, RoutedEventArgs e)
        {
            var windowManagerService = App.Current.ServiceHost.Services.GetService<IWindowManagerService>();
            windowManagerService?.ToggleCompactOverlayMode();
        }

        private bool TryPasteImage()
        {
            try
            {
                if (!Clipboard.GetContent().Contains(StandardDataFormats.Bitmap))
                    return false;
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                return false;
            }

            var command = ChatViewModel.AttachImageFromClipboardCommand;
            if (command.CanExecute(null))
                command.Execute(null);

            return true;
        }

        private void InputTextBox_Paste(object sender, TextControlPasteEventArgs e) => e.Handled = TryPasteImage();

        private async void InputTextBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            // A bitmap-only clipboard can leave the native text paste command disabled.
            if (e.Key is VirtualKey.V or VirtualKey.Insert)
            {
                var modifier = e.Key == VirtualKey.V ? VirtualKey.Control : VirtualKey.Shift;
                if (InputKeyboardSource.GetKeyStateForCurrentThread(modifier).HasFlag(CoreVirtualKeyStates.Down) && TryPasteImage())
                {
                    e.Handled = true;
                    return;
                }
            }

            if (e.Key == VirtualKey.Enter)
            {
                var shiftState = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift);
                if ((shiftState & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down)
                {
                    // Add newline only if Shift and Enter are pressed
                    var textBox = (TextBox)sender;
                    var selectionStart = textBox.SelectionStart;
                    textBox.Text = textBox.Text.Insert(selectionStart, Environment.NewLine);
                    textBox.SelectionStart = selectionStart + Environment.NewLine.Length;
                }
                else if (ChatViewModel.IsTyping)
                {
                    e.Handled = true;
                }
                else
                {
                    e.Handled = true;
                    await ChatViewModel.SendMessage();
                }
            }
        }

        private void ChatListView_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            TrackHistoryContainer(args);
            if (!_pendingInitialScrollToBottom)
            {
                return;
            }

            if (args.ItemIndex == ChatViewModel.TimelineMessages.Count - 1)
            {
                ScheduleScrollToBottom();
            }
        }

        private void MessagePresenter_TransientActionsRequested(object? sender, EventArgs e)
        {
            if (sender is not ChatMessagePresenter presenter)
            {
                return;
            }

            if (!ReferenceEquals(_activeTransientMessagePresenter, presenter))
            {
                _activeTransientMessagePresenter?.DismissTransientActions();
                _activeTransientMessagePresenter = presenter;
            }
        }

        private void MessagePresenter_ComposerFocusRequested(object? sender, EventArgs e)
        {
            InputTextBox.Focus(FocusState.Programmatic);
            InputTextBox.Select(InputTextBox.Text.Length, 0);
        }

        private void ChatScrollViewer_ViewChanging(object? sender, ScrollViewerViewChangingEventArgs e)
        {
            DismissTransientMessageActions();
        }

        private void DismissTransientMessageActions()
        {
            _activeTransientMessagePresenter?.DismissTransientActions();
            _activeTransientMessagePresenter = null;
        }

        private void AttachChatScrollViewer()
        {
            var scrollViewer = FindDescendant<ScrollViewer>(ChatListView);
            if (ReferenceEquals(scrollViewer, _chatScrollViewer))
            {
                return;
            }

            DetachChatScrollViewer();
            _chatScrollViewer = scrollViewer;
            if (_chatScrollViewer != null)
            {
                _chatScrollViewer.ViewChanging += ChatScrollViewer_ViewChanging;
                _chatScrollViewer.ViewChanged += ChatScrollViewer_ViewChanged;
                _chatScrollViewer.LayoutUpdated += ChatScrollViewer_LayoutUpdated;
            }
        }

        private void DetachChatScrollViewer()
        {
            if (_chatScrollViewer != null)
            {
                _chatScrollViewer.ViewChanging -= ChatScrollViewer_ViewChanging;
                _chatScrollViewer.ViewChanged -= ChatScrollViewer_ViewChanged;
                _chatScrollViewer.LayoutUpdated -= ChatScrollViewer_LayoutUpdated;
                _chatScrollViewer = null;
            }
        }

        private void UpdateCodingBar()
        {
            if (!IsLoaded || _isInitializingChat || _conversationReleased) return;
            var personal = ChatViewModel.IsActiveViewModel && !ChatViewModel.ShowJumpToLatest &&
                !ChatViewModel.IsRealtimeCallActive && !ChatViewModel.HasDiscussionDraft &&
                !ConversationLoadError.IsOpen && _identityCitationId == null;
            CodingBar.Show(ChatViewModel.Coding, personal ? ChatViewModel.CurrentConversation : null,
                ChatViewModel.Messages, ChatViewModel.IsTyping);
        }

        private void ChatViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(ChatPageViewModel.CurrentConversation) or nameof(ChatPageViewModel.Messages)
                or nameof(ChatPageViewModel.ShowJumpToLatest) or nameof(ChatPageViewModel.IsRealtimeCallActive)
                or nameof(ChatPageViewModel.HasDiscussionDraft)
                or nameof(ChatPageViewModel.IsTyping))
                UpdateCodingBar();

            if (e.PropertyName == nameof(ChatPageViewModel.CurrentConversation) &&
                _sourceAnswer != null && (_sourceAnswer.ConversationId != ChatViewModel.CurrentConversation?.Id ||
                ChatViewModel.CurrentConversation?.Fresh == true))
                _sourceDialog?.Hide();

            if (e.PropertyName == nameof(ChatPageViewModel.IsTyping) && ChatViewModel.IsTyping &&
                !_paging && _identityCitationId == null && _viewportFollow.IsFollowingLatest)
            {
                _viewportFollow.FollowLatest();
                ScheduleScrollToBottom();
            }
            if (e.PropertyName == nameof(ChatPageViewModel.ShowToolInvocations))
                UpdateToolHeaderVisibility();

            if (e.PropertyName == nameof(ChatPageViewModel.Messages))
            {
                TrackMessagesCollection(ChatViewModel.TimelineMessages);

                if (_pendingInitialScrollToBottom)
                {
                    ScheduleScrollToBottom();
                }
            }
        }

        private void UpdateToolHeaderVisibility()
        {
            var visibility = ChatViewModel.ShowToolInvocations ? Visibility.Visible : Visibility.Collapsed;
            foreach (var header in _toolHeaders.ToArray())
                header.Visibility = visibility;
        }

        private void TrackMessagesCollection(INotifyCollectionChanged? messages)
        {
            if (_trackedMessages != null)
            {
                _trackedMessages.CollectionChanged -= Messages_CollectionChanged;
            }

            _trackedMessages = messages;

            if (_trackedMessages != null)
            {
                _trackedMessages.CollectionChanged += Messages_CollectionChanged;
            }
        }

        private void Messages_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if ((_pendingInitialScrollToBottom || _viewportFollow.IsFollowingLatest) && ChatViewModel.TimelineMessages.Count > 0)
            {
                ScheduleScrollToBottom();
            }
        }

        private void ScheduleScrollToBottom()
        {
            if (_paging || _isInitializingChat || _conversationReleased || !IsLoaded || !ChatViewModel.IsActiveViewModel) return;
            if (_scrollScheduled) return;
            if (DispatcherQueue == null)
            {
                ScrollToBottom();
                return;
            }

            _scrollScheduled = true;
            if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                _scrollScheduled = false;
                if (IsLoaded && !_conversationReleased && !_isInitializingChat && ChatViewModel.IsActiveViewModel
                    && (_pendingInitialScrollToBottom || _viewportFollow.IsFollowingLatest)) ScrollToBottom();
            })) _scrollScheduled = false;
        }

        private void ChatScrollViewer_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e) => ObserveViewport();
        private void ChatScrollViewer_LayoutUpdated(object? sender, object e) => ObserveViewport();
        private void ObserveViewport()
        {
            if (_paging || _isInitializingChat || !ChatViewModel.IsActiveViewModel) return;
            ReportVisibleBoundary();
            if (_chatScrollViewer is { } viewer
                && _viewportFollow.Observe(viewer.VerticalOffset, viewer.ScrollableHeight)) ScheduleScrollToBottom();
        }

        private void ScrollToBottom()
        {
            var lastMessage = ChatViewModel.TimelineMessages.LastOrDefault();
            if (lastMessage == null)
            {
                _pendingInitialScrollToBottom = false;
                return;
            }

            // Let WinUI realize a virtualized row before measuring its final offset.
            // Forcing layout while the nested Markdown list replaces the streaming
            // preview can reenter measure and scroll an oversized row back to its top.
            if (ChatListView.ContainerFromItem(lastMessage) is null)
            {
                ChatListView.ScrollIntoView(lastMessage);
                return;
            }

            if (_chatScrollViewer is not { } viewer) return;
            if (viewer.ScrollableHeight - viewer.VerticalOffset > 0.5)
                viewer.ChangeView(null, viewer.ScrollableHeight, null, true);
            _pendingInitialScrollToBottom = false;
        }

        private async void exportButton_Click(object sender, RoutedEventArgs e)
        {
            await ChatViewModel.ExportChatToFile();
        }

        private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
        {
            var parent = VisualTreeHelper.GetParent(child);
            if (parent == null)
                return null;

            if (parent is T parentAsT)
                return parentAsT;
            else
                return FindParent<T>(parent);
        }

        private static T? FindDescendant<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null)
            {
                return null;
            }

            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            {
                var child = VisualTreeHelper.GetChild(parent, index);
                if (child is T typedChild)
                {
                    return typedChild;
                }

                var descendant = FindDescendant<T>(child);
                if (descendant != null)
                {
                    return descendant;
                }
            }

            return null;
        }

        private async void MainView_Loaded(object sender, RoutedEventArgs e)
        {
            AttachChatScrollViewer();
            await ChatViewModel.LoadVoiceModelsAsync();
        }
    }
}
