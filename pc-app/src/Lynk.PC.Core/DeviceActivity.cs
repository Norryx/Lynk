using System.Collections.Concurrent;
using System.Net;

namespace Lynk.PC.Core;

/// <summary>Where a paired TV was last heard from. Kept in memory only: it is not secret, but it is stale after a restart.</summary>
public sealed record DeviceContact(IPAddress Address, DateTimeOffset At);

public sealed class DeviceActivity(TimeProvider? time = null)
{
    private readonly ConcurrentDictionary<string, DeviceContact> _last = new();
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public void Record(string deviceId, IPAddress? address)
    {
        if (address is null) return;
        _last[deviceId] = new DeviceContact(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address, _time.GetUtcNow());
    }

    public DeviceContact? Last(string deviceId) => _last.TryGetValue(deviceId, out var c) ? c : null;
}
