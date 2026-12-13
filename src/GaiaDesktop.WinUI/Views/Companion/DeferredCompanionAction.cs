using System;

namespace GaiaDesktop.WinUI.Views.Companion;

/// <summary>Coalesces UI-thread requests until the dispatcher leaves the current XAML callback.</summary>
internal sealed class DeferredCompanionAction(Func<Action, bool> post)
{
    private bool queued;
    private Action? pending;

    public bool Request(Action action)
    {
        pending = action;
        if (queued) return true;
        queued = true;
        if (post(Run)) return true;
        queued = false;
        pending = null;
        return false;
    }

    public void Cancel() => pending = null;

    private void Run()
    {
        queued = false;
        var current = pending;
        pending = null;
        current?.Invoke();
    }
}
