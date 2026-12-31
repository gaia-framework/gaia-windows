using System;
using System.ComponentModel;
using System.Windows.Input;
using GaiaDesktop.Shared.ViewModels.Voice;
using GaiaDesktop.WinUI.Helpers;
using GaiaDesktop.WinUI.Services.Voice;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class LiveCameraDialog : ContentDialog
{
    private readonly ICommand endCall;
    private LiveCallViewModel Owner { get; }

    public bool ReviewActivity { get; private set; }

    public LiveCameraDialog(LiveCallViewModel owner, ICommand endCall, XamlRoot root)
    {
        Owner = owner;
        this.endCall = endCall;
        InitializeComponent();
        XamlRoot = root;
        Resize(root);
        UpdateAudio();
    }

    private void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        // Never send frames if another dialog prevented presentation or the call changed while opening.
        if (!Owner.ShowCamera || !Owner.StartCameraCommand.CanExecute(null))
        {
            Hide();
            return;
        }

        XamlRoot.Changed += RootChanged;
        Owner.PropertyChanged += CallChanged;
        StopButton.Focus(FocusState.Programmatic);
        Owner.StartCameraCommand.Execute(null);
    }

    private void OnClosing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        // Stop immediately, including on Escape, rather than waiting for the dismissal animation.
        Owner.PropertyChanged -= CallChanged;
        Preview.Source = null;
        if (Owner.SharingCamera)
            Owner.StopCamera();
    }

    private void OnClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        if (XamlRoot != null)
            XamlRoot.Changed -= RootChanged;
    }

    private void RootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Resize(sender);

    private void Resize(XamlRoot root)
    {
        var size = DialogViewport.Constrain(root.Size.Width, root.Size.Height, 1600, 1100, verticalChrome: 104);
        Layout.Width = size.Width;
        Layout.Height = Math.Min(size.Height, Math.Max(400, size.Width * 9 / 16 + 162));

        var labels = size.Width >= 700 ? Visibility.Visible : Visibility.Collapsed;
        MicText.Visibility = labels;
        SwitchText.Visibility = labels;
        OutputText.Visibility = labels;
        EndText.Visibility = labels;
        ActivityText.Visibility = labels;
        CaptionArea.Height = size.Height < 380 ? 26 : 48;
    }

    private void CallChanged(object? sender, PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(LiveCallViewModel.SharingCamera) when !Owner.SharingCamera:
                Hide();
                break;
            case nameof(LiveCallViewModel.CameraPreview):
                Preview.Source = (Owner.CameraPreview as WinCameraPreview)?.Surface;
                Starting.IsActive = Preview.Source == null;
                break;
            case nameof(LiveCallViewModel.MicrophoneLabel):
            case nameof(LiveCallViewModel.OutputLabel):
            case nameof(LiveCallViewModel.CaptionPreview):
                UpdateAudio();
                break;
        }
    }

    private void UpdateAudio()
    {
        MicIcon.Glyph = Owner.MicrophoneMuted ? "\uEC54" : "\uE720";
        OutputIcon.Glyph = Owner.OutputMuted ? "\uE74F" : "\uE767";
        if (string.IsNullOrWhiteSpace(Owner.CaptionPreview))
        {
            if (Owner.MicrophoneMuted)
                Caption.Text = "Microphone muted";
            else
                Caption.Text = "Listening";
        }
        else
            Caption.Text = Owner.CaptionPreview;
    }

    private void CaptionResized(object sender, SizeChangedEventArgs args) =>
        CaptionScroller.ChangeView(null, CaptionScroller.ScrollableHeight, null, disableAnimation: true);

    private void StopSharing_Click(object sender, RoutedEventArgs args) => Hide();

    private void DialogKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Escape)
            return;

        args.Handled = true;
        Hide();
    }

    private void Activity_Click(object sender, RoutedEventArgs args)
    {
        ReviewActivity = true;
        Hide();
    }

    private void EndCall_Click(object sender, RoutedEventArgs args)
    {
        if (Owner.SharingCamera && endCall.CanExecute(null))
        {
            Owner.StopCamera();
            endCall.Execute(null);
        }
    }
}
