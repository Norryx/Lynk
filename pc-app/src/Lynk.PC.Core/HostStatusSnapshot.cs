namespace Lynk.PC.Core;

/// <summary>Immutable view of the host lifecycle at a point in time.</summary>
public sealed record HostStatusSnapshot(
    HostState State,
    string? ActiveSessionId = null,
    string? ErrorCode = null,
    string? ErrorMessage = null)
{
    public static HostStatusSnapshot Initial { get; } = new(HostState.Offline);
}
