namespace Lynk.PC.Core;

/// <summary>
/// Lifecycle state of the PC host. <see cref="Offline"/> is local only: the agent is not running,
/// so nothing is reported over the companion API. The other values match the
/// <c>HostStatus.state</c> enum in host-api.openapi.yaml.
/// </summary>
public enum HostState
{
    Offline,
    Starting,
    Ready,
    Streaming,
    Error,
}

public static class HostStateExtensions
{
    /// <summary>Wire name used by the companion API, or null for states that are never reported.</summary>
    public static string? ToApiName(this HostState state) => state switch
    {
        HostState.Starting => "starting",
        HostState.Ready => "ready",
        HostState.Streaming => "streaming",
        HostState.Error => "error",
        _ => null,
    };
}
