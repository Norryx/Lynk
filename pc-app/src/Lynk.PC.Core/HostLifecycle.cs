namespace Lynk.PC.Core;

/// <summary>Result of applying an event to a snapshot.</summary>
public readonly record struct TransitionResult(bool Accepted, HostStatusSnapshot Snapshot);

/// <summary>
/// Pure transition table for the host lifecycle. Allowed transitions:
/// Offline -> Starting; Starting -> Ready | Error | Offline;
/// Ready -> Streaming | Starting | Error | Offline; Streaming -> Ready | Starting | Error | Offline;
/// Error -> Starting | Offline.
/// An event that is not valid in the current state is rejected and the snapshot is unchanged.
/// </summary>
public static class HostLifecycle
{
    public static TransitionResult Apply(HostStatusSnapshot current, HostEvent evt)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(evt);

        HostStatusSnapshot? next = (current.State, evt) switch
        {
            (HostState.Offline or HostState.Error, HostEvent.StartRequested)
                => new(HostState.Starting),

            (HostState.Starting, HostEvent.BecameReady)
                => new(HostState.Ready),

            (HostState.Ready, HostEvent.SessionStarted s) when !string.IsNullOrWhiteSpace(s.SessionId)
                => new(HostState.Streaming, ActiveSessionId: s.SessionId),

            (HostState.Streaming, HostEvent.SessionEnded)
                => new(HostState.Ready),

            (HostState.Ready or HostState.Streaming, HostEvent.DependencyLost)
                => new(HostState.Starting),

            (HostState.Starting or HostState.Ready or HostState.Streaming, HostEvent.Failed f)
                => new(HostState.Error, ErrorCode: f.Code, ErrorMessage: f.Message),

            (not HostState.Offline, HostEvent.Stopped)
                => new(HostState.Offline),

            _ => null,
        };

        return next is null
            ? new TransitionResult(false, current)
            : new TransitionResult(true, next);
    }
}
