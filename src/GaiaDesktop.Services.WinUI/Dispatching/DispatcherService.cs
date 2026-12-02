using GaiaDesktop.Services.Dispatching;
using GaiaDesktop.Shared.Services.Common;
using Microsoft.UI.Dispatching;
using System;
using System.Threading.Tasks;

namespace GaiaDesktop.Services.WinUI.Dispatching;

public sealed class DispatcherService : IDispatcherService
{
    private readonly QueuedDispatcherService dispatcher;

    public DispatcherService()
    {
        var queue = DispatcherQueue.GetForCurrentThread() ?? throw new InvalidOperationException("DispatcherQueue is not available on the current thread.");
        dispatcher = new(action => queue.TryEnqueue(() => action()));
    }

    public Task RunOnUIThreadAsync(Action action) => dispatcher.RunOnUIThreadAsync(action);
}
