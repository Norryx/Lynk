namespace Lynk.PC.Core;

/// <summary>Thread-safe holder of the current host snapshot that applies <see cref="HostEvent"/>s.</summary>
public sealed class HostLifecycleManager
{
    private readonly object _gate = new();
    private HostStatusSnapshot _current = HostStatusSnapshot.Initial;

    public event EventHandler<HostStatusSnapshot>? Changed;

    public HostStatusSnapshot Current
    {
        get { lock (_gate) { return _current; } }
    }

    /// <summary>Applies the event. Returns false (and changes nothing) when it is invalid in the current state.</summary>
    public bool TryApply(HostEvent evt)
    {
        HostStatusSnapshot updated;
        lock (_gate)
        {
            var result = HostLifecycle.Apply(_current, evt);
            if (!result.Accepted)
            {
                return false;
            }
            _current = updated = result.Snapshot;
        }
        Changed?.Invoke(this, updated);
        return true;
    }
}
