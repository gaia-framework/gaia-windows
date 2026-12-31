using System;
using System.ComponentModel;
using System.Windows.Input;
using Gaia.Sdk.Contracts.Models.Chat;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Input;

namespace GaiaDesktop.WinUI.Controls
{
    public sealed partial class ChatMessagePresenter : UserControl
    {
        public static readonly DependencyProperty MessageProperty = DependencyProperty.Register(
            nameof(Message),
            typeof(ChatMessageViewModel),
            typeof(ChatMessagePresenter),
            new PropertyMetadata(null, OnMessageChanged));

        public static readonly DependencyProperty BodyTemplateSelectorProperty = DependencyProperty.Register(
            nameof(BodyTemplateSelector),
            typeof(DataTemplateSelector),
            typeof(ChatMessagePresenter),
            new PropertyMetadata(null));

        public static readonly DependencyProperty BodyTemplateProperty = DependencyProperty.Register(
            nameof(BodyTemplate), typeof(DataTemplate), typeof(ChatMessagePresenter), new PropertyMetadata(null));

        public DataTemplate? BodyTemplate
        {
            get => (DataTemplate?)GetValue(BodyTemplateProperty);
            set => SetValue(BodyTemplateProperty, value);
        }

        public static readonly DependencyProperty ActivityTemplateProperty = DependencyProperty.Register(
            nameof(ActivityTemplate), typeof(DataTemplate), typeof(ChatMessagePresenter), new PropertyMetadata(null));
        public DataTemplate? ActivityTemplate
        {
            get => (DataTemplate?)GetValue(ActivityTemplateProperty);
            set => SetValue(ActivityTemplateProperty, value);
        }

        public static readonly DependencyProperty IsAssistantProperty = DependencyProperty.Register(
            nameof(IsAssistant),
            typeof(bool),
            typeof(ChatMessagePresenter),
            new PropertyMetadata(false, OnPresentationChanged));

        private ListViewItem? _itemContainer;
        private bool _isPointerInside;
        private bool _hasKeyboardFocus;
        private bool _isTouchRevealed;

        public ChatMessagePresenter()
        {
            InitializeComponent();
            AddHandler(
                RightTappedEvent,
                new RightTappedEventHandler(RootControl_RightTapped),
                handledEventsToo: true);
        }

        public event EventHandler? ComposerFocusRequested;
        public event EventHandler? TransientActionsRequested;

        public ChatMessageViewModel? Message
        {
            get => (ChatMessageViewModel?)GetValue(MessageProperty);
            set => SetValue(MessageProperty, value);
        }

        public DataTemplateSelector? BodyTemplateSelector
        {
            get => (DataTemplateSelector?)GetValue(BodyTemplateSelectorProperty);
            set => SetValue(BodyTemplateSelectorProperty, value);
        }

        public bool IsAssistant
        {
            get => (bool)GetValue(IsAssistantProperty);
            set => SetValue(IsAssistantProperty, value);
        }

        private async void Sources_Click(object sender, RoutedEventArgs args)
        {
            if (Message?.WebSources is not { } sources) return;
            var rows = new StackPanel { Spacing = 8 };
            foreach (var group in System.Linq.Enumerable.GroupBy(sources.GetDisplayEntries(), entry => entry.CitedInAnswer))
            {
                rows.Children.Add(new TextBlock { Text = group.Key ? "Cited in answer" : "Other retrieved sources",
                    Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
                foreach (var source in group)
                    rows.Children.Add(new HyperlinkButton { Content = source.Title ?? source.SafeUri!.Host, NavigateUri = source.SafeUri });
            }
            await new ContentDialog { Title = "Sources", Content = new ScrollViewer { Content = rows }, CloseButtonText = "Close", XamlRoot = XamlRoot }.ShowAsync();
        }

        public void DismissTransientActions()
        {
            _isTouchRevealed = false;
            UpdatePresentation();
        }

        private static void OnMessageChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args)
        {
            var presenter = (ChatMessagePresenter)dependencyObject;
            if (args.OldValue is ChatMessageViewModel oldMessage)
            {
                oldMessage.PropertyChanged -= presenter.Message_PropertyChanged;
            }

            if (args.NewValue is ChatMessageViewModel newMessage)
            {
                newMessage.PropertyChanged += presenter.Message_PropertyChanged;
            }

            presenter.UpdatePresentation();
        }

        private static void OnPresentationChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args)
        {
            ((ChatMessagePresenter)dependencyObject).UpdatePresentation();
        }

        private RunInspectorViewModel? _inspector;

        private async void Inspect_Click(object sender, RoutedEventArgs args)
        {
            if (IsAssistant && _inspector is { Valid: true } inspector && Message?.SourceRunId is { Length: > 0 } id)
                await inspector.OpenAsync(id);
        }

        private void InspectorChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(RunInspectorViewModel.Available))
                UpdatePresentation();
        }

        private void RootControl_Loaded(object sender, RoutedEventArgs e)
        {
            _inspector = FindAncestor<Views.Pages.ChatPage>(this)?.ChatViewModel.Inspector;
            if (_inspector != null)
                _inspector.PropertyChanged += InspectorChanged;

            _itemContainer = FindAncestor<ListViewItem>(this);
            if (_itemContainer != null)
            {
                _itemContainer.GotFocus += ItemContainer_GotFocus;
                _itemContainer.LostFocus += ItemContainer_LostFocus;
                _itemContainer.ContextFlyout = MessageCommandsFlyout;
            }

            UpdatePresentation();
        }

        private void RootControl_Unloaded(object sender, RoutedEventArgs e)
        {
            if (_inspector != null)
                _inspector.PropertyChanged -= InspectorChanged;
            _inspector = null;

            if (_itemContainer != null)
            {
                _itemContainer.GotFocus -= ItemContainer_GotFocus;
                _itemContainer.LostFocus -= ItemContainer_LostFocus;
                if (ReferenceEquals(_itemContainer.ContextFlyout, MessageCommandsFlyout))
                {
                    _itemContainer.ContextFlyout = null;
                }
            }

            _itemContainer = null;
            _isPointerInside = false;
            _hasKeyboardFocus = false;
            _isTouchRevealed = false;
        }

        private void RootControl_PointerEntered(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerDeviceType is PointerDeviceType.Mouse or PointerDeviceType.Pen)
            {
                _isPointerInside = true;
                UpdatePresentation();
            }
        }

        private void RootControl_PointerExited(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerDeviceType is PointerDeviceType.Mouse or PointerDeviceType.Pen)
            {
                _isPointerInside = false;
                UpdatePresentation();
            }
        }

        private void RootControl_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (!IsAssistant && e.PointerDeviceType is PointerDeviceType.Touch or PointerDeviceType.Pen)
            {
                _isTouchRevealed = true;
                TransientActionsRequested?.Invoke(this, EventArgs.Empty);
                UpdatePresentation();
            }
        }

        private void RootControl_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (Message?.CanShowTextActions != true)
            {
                return;
            }

            e.Handled = true;
            MessageCommandsFlyout.ShowAt(this, new FlyoutShowOptions
            {
                Position = e.GetPosition(this),
            });
        }

        private void ItemContainer_GotFocus(object sender, RoutedEventArgs e)
        {
            _hasKeyboardFocus = true;
            UpdatePresentation();
        }

        private void ItemContainer_LostFocus(object sender, RoutedEventArgs e)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                var focusedElement = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
                _hasKeyboardFocus = focusedElement != null && IsDescendantOf(focusedElement, _itemContainer);
                UpdatePresentation();
            });
        }

        private void Message_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(ChatMessageViewModel.CanShowTextActions)
                or nameof(ChatMessageViewModel.SourceRunId)
                or nameof(ChatMessageViewModel.HasWebSources)
                or nameof(ChatMessageViewModel.CanReadAloud)
                or nameof(ChatMessageViewModel.ReadAloudState))
            {
                UpdatePresentation();
            }
        }

        private void CopyButton_Click(object sender, RoutedEventArgs e)
        {
            ExecuteCommand(Message?.CopyCommand);
        }

        private void UserActionsButton_Click(object sender, RoutedEventArgs e)
        {
            if (Message?.CanShowTextActions == true) MessageCommandsFlyout.ShowAt(UserActionsButton);
        }

        private void UseAsPromptButton_Click(object sender, RoutedEventArgs e)
        {
            ExecuteCommand(Message?.UseAsPromptCommand);
            ComposerFocusRequested?.Invoke(this, EventArgs.Empty);
        }

        private void ReadAloudButton_Click(object sender, RoutedEventArgs e)
        {
            if (Message?.ReadAloudState == MessageReadAloudState.Idle)
            {
                ExecuteCommand(Message.ReadAloudCommand);
            }
            else
            {
                ExecuteCommand(Message?.StopReadAloudCommand);
            }
        }

        private void ExecuteCommand(ICommand? command)
        {
            if (Message != null && command?.CanExecute(Message) == true)
            {
                command.Execute(Message);
            }
        }

        private void UpdatePresentation()
        {
            if (ActionBar == null || MessageBody == null)
            {
                return;
            }

            MessageBody.HorizontalAlignment = IsAssistant ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            ActionBar.HorizontalAlignment = IsAssistant ? HorizontalAlignment.Left : HorizontalAlignment.Right;

            var canShowActions = Message?.CanShowTextActions == true;
            var canInspect = IsAssistant && _inspector?.Valid == true && !string.IsNullOrWhiteSpace(Message?.SourceRunId);
            UpdateActionVisibility(canShowActions, canInspect);

            ContextSources.Visibility = IsAssistant && Message?.HasWebSources == true ? Visibility.Visible : Visibility.Collapsed;
            ContextReadAloudButton.Visibility = IsAssistant && Message?.CanReadAloud == true
                ? Visibility.Visible
                : Visibility.Collapsed;
            ReadAloudButton.Visibility = IsAssistant && Message?.CanReadAloud == true
                ? Visibility.Visible
                : Visibility.Collapsed;

            UpdateActionFocus();

            if (_itemContainer != null)
            {
                _itemContainer.ContextFlyout = canShowActions || canInspect ? MessageCommandsFlyout : null;
            }

            UpdateReadAloudPresentation();
        }

        private void UpdateActionFocus()
        {
            var actionsRevealed = IsAssistant || _isPointerInside || _hasKeyboardFocus || _isTouchRevealed;
            // Opacity affects only this same-row affordance; it never reserves vertical space.
            UserActionsButton.Opacity = actionsRevealed ? 1 : 0;
            UserActionsButton.IsHitTestVisible = actionsRevealed;
            ActionBar.Opacity = actionsRevealed ? 1 : 0;
            ActionBar.IsHitTestVisible = actionsRevealed;
            CopyButton.IsTabStop = actionsRevealed;
            ReadAloudButton.IsTabStop = actionsRevealed && IsAssistant;
            UseAsPromptButton.IsTabStop = actionsRevealed;
        }

        private void UpdateActionVisibility(bool canShowActions, bool canInspect)
        {
            ActionBar.Visibility = IsAssistant && (canShowActions || canInspect) ? Visibility.Visible : Visibility.Collapsed;
            CopyButton.Visibility = UseAsPromptButton.Visibility = ContextCopy.Visibility = ContextPrompt.Visibility =
                canShowActions ? Visibility.Visible : Visibility.Collapsed;
            UserActionsButton.Visibility = !IsAssistant && canShowActions ? Visibility.Visible : Visibility.Collapsed;
            // This is the user row's keyboard entry point. GotFocus bubbles to the item container
            // and reveals it synchronously; gating TabStop on hover would make it unreachable.
            UserActionsButton.IsTabStop = !IsAssistant && canShowActions;
            InspectButton.Visibility = ContextInspect.Visibility = canInspect ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateReadAloudPresentation()
        {
            var state = Message?.ReadAloudState ?? MessageReadAloudState.Idle;
            var label = state switch
            {
                MessageReadAloudState.Synthesizing => "Cancel read aloud",
                MessageReadAloudState.Playing => "Stop reading aloud",
                _ => "Read aloud",
            };
            var glyph = state == MessageReadAloudState.Playing ? "\uE71A" : "\uE767";

            ReadAloudIcon.Glyph = glyph;
            ContextReadAloudIcon.Glyph = glyph;
            ReadAloudIcon.Visibility = state == MessageReadAloudState.Synthesizing
                ? Visibility.Collapsed
                : Visibility.Visible;
            ReadAloudProgress.Visibility = state == MessageReadAloudState.Synthesizing
                ? Visibility.Visible
                : Visibility.Collapsed;
            ReadAloudProgress.IsActive = state == MessageReadAloudState.Synthesizing;
            ToolTipService.SetToolTip(ReadAloudButton, label);
            ToolTipService.SetToolTip(ContextReadAloudButton, label);
            AutomationProperties.SetName(ReadAloudButton, label);
            AutomationProperties.SetName(ContextReadAloudButton, label);
            ContextReadAloudButton.Label = label;
        }

        private static T? FindAncestor<T>(DependencyObject child) where T : DependencyObject
        {
            var current = VisualTreeHelper.GetParent(child);
            while (current != null)
            {
                if (current is T match)
                {
                    return match;
                }

                current = VisualTreeHelper.GetParent(current);
            }

            return null;
        }

        private static bool IsDescendantOf(DependencyObject child, DependencyObject? ancestor)
        {
            if (ancestor == null)
            {
                return false;
            }

            var current = child;
            while (current != null)
            {
                if (ReferenceEquals(current, ancestor))
                {
                    return true;
                }

                current = VisualTreeHelper.GetParent(current);
            }

            return false;
        }
    }
}
