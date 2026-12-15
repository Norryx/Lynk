namespace Lynk.PC.Core;

/// <summary>Inputs that move the host through its lifecycle.</summary>
public abstract record HostEvent
{
    private HostEvent() { }

    /// <summary>The agent was asked to start (or restart after a failure).</summary>
    public sealed record StartRequested : HostEvent;

    /// <summary>Dependencies (agent, and later Sunshine) are up and the host can accept sessions.</summary>
    public sealed record BecameReady : HostEvent;

    /// <summary>A TV session began.</summary>
    public sealed record SessionStarted(string SessionId) : HostEvent;

    /// <summary>The active TV session ended.</summary>
    public sealed record SessionEnded : HostEvent;

    /// <summary>A required component failed. <paramref name="Code"/> is a stable machine-readable code.</summary>
    public sealed record Failed(string Code, string Message) : HostEvent;

    /// <summary>A dependency was lost while running; go back to starting.</summary>
    public sealed record DependencyLost : HostEvent;

    /// <summary>The agent stopped.</summary>
    public sealed record Stopped : HostEvent;
}
