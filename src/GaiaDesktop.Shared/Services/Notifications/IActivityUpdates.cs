namespace GaiaDesktop.Shared.Services.Notifications;

/// <summary>A hint only. Subscribers fetch owner-authorized state and never display event payloads.</summary>
public interface IActivityUpdates
{
    event Action? ActivityChanged;

    void InvalidateActivity();
}
