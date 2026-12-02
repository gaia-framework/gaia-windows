using System;
using GaiaDesktop.Shared.ViewModels.Voice;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class VoiceRecordingsDialog : ContentDialog
{
    public VoiceRecordingsDialog(LiveCallViewModel owner)
    {
        InitializeComponent();
        Recordings.ViewModel = owner;
        Opened += (_, _) =>
        {
            if (XamlRoot != null)
                XamlRoot.Changed += RootChanged;

            Resize();
        };
        Closed += (_, _) =>
        {
            if (XamlRoot != null)
                XamlRoot.Changed -= RootChanged;
        };
    }

    private void RootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Resize();

    private void Resize()
    {
        if (XamlRoot == null)
            return;

        Body.Width = Math.Max(180, Math.Min(704, XamlRoot.Size.Width - 96));
        Body.MaxHeight = Math.Max(120, XamlRoot.Size.Height - 220);
    }
}
