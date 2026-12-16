namespace GaiaDesktop.Shared.Services.Notifications;

public interface IActivityPushEvents
{
    event Func<string, Task>? ActivityReceived;
}

/// <summary>A hint only. Subscribers fetch owner-authorized state and never display event payloads.</summary>
public interface IActivityUpdates
{
    event Action? ActivityChanged;

    void InvalidateActivity();

    void InvalidateAssignmentAlerts();
}
