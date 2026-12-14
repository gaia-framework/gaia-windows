using System;

namespace GaiaDesktop.WinUI.Services.Voice;

/// <summary>Ownership of the standalone Live avatar, independent of the call lifetime.</summary>
internal sealed class VoiceCompanionWindowState
{
    public bool IsVisible { get; private set; }
    public event Action? VisibilityChanged;

    public void Update(bool shown, bool minimized, bool coveredByMain)
    {
        var visible = shown && !minimized && !coveredByMain;
        if (visible == IsVisible) return;

        IsVisible = visible;
        VisibilityChanged?.Invoke();
    }

    public static bool OwnsCall(string role, bool popOutVisible, bool shellEntry) => role switch
    {
        "Auxiliary" => popOutVisible,
        "Dock" => !popOutVisible && shellEntry,
        "Full" => !popOutVisible && !shellEntry,
        _ => true
    };
}
