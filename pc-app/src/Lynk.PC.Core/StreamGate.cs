namespace Lynk.PC.Core;

/// <summary>
/// The PC streams to one device at a time. A device asks before it starts a stream and is refused while another one has it.
/// Whether a stream runs is read from the streaming host each time, never remembered here, so nothing can get stuck.
/// </summary>
public sealed class StreamGate(Func<bool> streaming, TimeProvider? time = null, TimeSpan? hold = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    /// <summary>Covers the gap between the permission and the stream itself: a game can take a while to start.</summary>
    private readonly TimeSpan _hold = hold ?? TimeSpan.FromSeconds(30);
    private readonly object _lock = new();
    private string? _owner;
    private DateTimeOffset _heldUntil;

    /// <summary>Gives the stream to <paramref name="deviceId"/> unless another device has it.</summary>
    public bool TryBegin(string deviceId)
    {
        lock (_lock)
        {
            if (!IsFreeFor(deviceId)) return false;
            _owner = deviceId;
            _heldUntil = _time.GetUtcNow() + _hold;
            return true;
        }
    }

    /// <summary>False while another device streams or is about to: its game must not be closed or replaced.</summary>
    public bool Allows(string deviceId)
    {
        lock (_lock) return IsFreeFor(deviceId);
    }

    // A running stream whose owner is unknown (Lynk was restarted meanwhile) belongs to somebody else.
    private bool IsFreeFor(string deviceId) =>
        _owner == deviceId || (_time.GetUtcNow() >= _heldUntil && !streaming());
}
