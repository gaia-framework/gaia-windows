using System.Collections.Concurrent;

namespace GaiaDesktop.Shared.Services.Integrations;

/// <summary>Prevents overlapping permission writes across settings-page navigation and account refreshes.</summary>
public sealed class IntegrationPermissionWrites
{
    private readonly ConcurrentDictionary<(string Provider, string Account), byte> _pending = new();

    public event EventHandler<IntegrationPermissionWriteChangedEventArgs>? Changed;

    public bool IsPending(string provider, string account) => _pending.ContainsKey((provider, account));

    public bool TryBegin(string provider, string account)
    {
        if (!_pending.TryAdd((provider, account), 0))
            return false;

        Changed?.Invoke(this, new IntegrationPermissionWriteChangedEventArgs(provider, account, isPending: true));

        return true;
    }

    public void Complete(string provider, string account)
    {
        if (_pending.TryRemove((provider, account), out _))
            Changed?.Invoke(this, new IntegrationPermissionWriteChangedEventArgs(provider, account, isPending: false));
    }
}

public sealed class IntegrationPermissionWriteChangedEventArgs(string provider, string account, bool isPending) : EventArgs
{
    public string Provider { get; } = provider;
    public string Account { get; } = account;
    public bool IsPending { get; } = isPending;
}
