namespace GaiaDesktop.Shared.Models.Notifications;

// These strings can appear on the lock screen. Leave prompts and provider errors in the editor.
public sealed record VideoResultAlert(bool Saved, string? MediaId)
{
    public string Title => Saved ? "Video saved" : "Video generation needs attention";

    public string Preview => Saved
        ? "Open your Media Library to view the video."
        : "Check your Media Library before submitting again.";
}
