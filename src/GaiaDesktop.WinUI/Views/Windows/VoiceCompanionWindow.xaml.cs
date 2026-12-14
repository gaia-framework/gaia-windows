using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.WinUI.Helpers;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using WinRT.Interop;

namespace GaiaDesktop.WinUI.Views.Companion
{
    public sealed partial class VoiceCompanionWindow : Window
    {
        private const double StackedButtonsWidth = 340;
        private const double CompactWidth = 430;
        private readonly Action _openVoicePage;
        private AppWindow? _appWindow;
        private bool _titleBarInitialized;

        public VoiceCompanionWindow(IVoiceSessionManager voiceSessionManager, Action openVoicePage)
        {
            InitializeComponent();

            _openVoicePage = openVoicePage;
            LayoutRoot.DataContext = voiceSessionManager;
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(CustomTitleBar);

            Activated += VoiceCompanionWindow_Activated;
            SizeChanged += VoiceCompanionWindow_SizeChanged;
            CustomTitleBar.Loaded += CustomTitleBar_Loaded;
        }

        private void VoiceCompanionWindow_Activated(object sender, WindowActivatedEventArgs e)
        {
            if (_titleBarInitialized)
            {
                return;
            }

            TitleBarHelper.SetupTitleBar(this);
            ApplyTitleBarMetrics();
            _titleBarInitialized = true;

            UpdateResponsiveLayout();
        }

        private void CustomTitleBar_Loaded(object sender, RoutedEventArgs e)
        {
            ApplyTitleBarMetrics();
        }

        private void VoiceCompanionWindow_SizeChanged(object sender, WindowSizeChangedEventArgs args)
        {
            ApplyTitleBarMetrics();
            UpdateResponsiveLayout();
        }

        private void ApplyTitleBarMetrics()
        {
            _appWindow ??= GetAppWindow();
            if (_appWindow == null || CustomTitleBar.XamlRoot == null)
            {
                return;
            }

            var scale = CustomTitleBar.XamlRoot.RasterizationScale;
            var titleBar = _appWindow.TitleBar;
            titleBar.PreferredHeightOption = TitleBarHeightOption.Standard;

            TitleBarRow.Height = new GridLength(Math.Max(30, titleBar.Height / scale));
            CustomTitleBar.Height = Math.Max(30, titleBar.Height / scale);
            LeftInsetColumn.Width = new GridLength(titleBar.LeftInset / scale);
            RightInsetColumn.Width = new GridLength(titleBar.RightInset / scale);
        }

        private AppWindow? GetAppWindow()
        {
            var handle = WindowNative.GetWindowHandle(this);
            if (handle == IntPtr.Zero)
            {
                return null;
            }

            var windowId = Win32Interop.GetWindowIdFromWindow(handle);
            return AppWindow.GetFromWindowId(windowId);
        }

        private void UpdateResponsiveLayout()
        {
            var width = Bounds.Width;
            var isCompact = width > 0 && width < CompactWidth;
            var stackButtons = width > 0 && width < StackedButtonsWidth;

            ActionButtonsPanel.Orientation = stackButtons ? Orientation.Vertical : Orientation.Horizontal;
            ConnectButton.HorizontalAlignment = stackButtons ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
            DisconnectButton.HorizontalAlignment = stackButtons ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
            OpenVoiceButton.HorizontalAlignment = stackButtons ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;

            HeroIconBadge.Width = isCompact ? 34 : 42;
            HeroIconBadge.Height = isCompact ? 34 : 42;
            HeroIconBadge.CornerRadius = new CornerRadius(isCompact ? 17 : 21);
            HeroContentPanel.Spacing = isCompact ? 2 : 4;
            HeroEyebrowText.FontSize = isCompact ? 11 : 13;
            HeroTitleText.FontSize = isCompact ? 18 : 22;
            HeroStatusText.FontSize = isCompact ? 13 : 14;
            HeroSummaryText.MaxLines = isCompact ? 2 : 3;
            InstructionsTextBox.MinHeight = isCompact ? 72 : 96;
            TranscriptTextBlock.MinHeight = isCompact ? 72 : 140;
            TranscriptCard.Padding = isCompact ? new Thickness(12) : new Thickness(14);
        }

        private void OpenVoicePageButton_Click(object sender, RoutedEventArgs e)
        {
            _openVoicePage();
        }
    }
}
