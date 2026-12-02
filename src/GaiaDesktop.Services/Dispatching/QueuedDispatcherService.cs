using GaiaDesktop.Shared.Services.Common;

namespace GaiaDesktop.Services.Dispatching;
/// <summary>Awaits queued UI work without running the caller inside the UI callback.</summary>
public sealed class QueuedDispatcherService(Func<Action, bool> enqueue) : IDispatcherService
{
    public Task RunOnUIThreadAsync(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        if (!enqueue(() =>
        {
            try
            {
                action();
                completion.SetResult();
            }
            catch (Exception error)
            {
                completion.SetException(error);
            }
        }))
            throw new InvalidOperationException("Failed to enqueue the action on the UI thread.");

        return completion.Task;
    }
}
