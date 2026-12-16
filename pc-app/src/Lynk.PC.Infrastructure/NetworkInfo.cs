using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Lynk.PC.Core;

namespace Lynk.PC.Infrastructure;

public sealed record LanAddress(string InterfaceName, IPAddress Address);

/// <summary>One adapter's addresses, so the choice of the adapter to wake can be tested without real hardware.</summary>
public sealed record AdapterAddresses(byte[] Mac, IReadOnlyList<(IPAddress Address, IPAddress Mask)> IPv4);

/// <summary>Private IPv4 addresses of active network interfaces, used for discovery and the manual-connection screen.</summary>
public static class NetworkInfo
{
    public static IReadOnlyList<LanAddress> PrivateIPv4Addresses()
    {
        var result = new List<LanAddress>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up
                || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }
            foreach (var ua in nic.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.AddressFamily == AddressFamily.InterNetwork && IsPrivate(ua.Address))
                {
                    result.Add(new LanAddress(nic.Name, ua.Address));
                }
            }
        }
        // Prefer interfaces that have a default gateway (the real LAN) over virtual adapters.
        return result
            .OrderByDescending(a => HasGateway(a.InterfaceName))
            .ToList();
    }

    /// <summary>
    /// The wake data of the adapter that owns <paramref name="reachedAt"/>, the address the TV actually connected to,
    /// so a virtual or VPN adapter is never offered. Null when no adapter with a hardware address has it.
    /// </summary>
    public static WakeTarget? WakeTargetFor(IPAddress? reachedAt, IEnumerable<AdapterAddresses>? adapters = null)
    {
        if (reachedAt is null) return null;
        var address = reachedAt.IsIPv4MappedToIPv6 ? reachedAt.MapToIPv4() : reachedAt;
        foreach (var adapter in adapters ?? Adapters())
        {
            if (adapter.Mac.Length != 6 || adapter.Mac.All(b => b == 0)) continue;
            foreach (var (own, mask) in adapter.IPv4)
            {
                if (!own.Equals(address)) continue;
                var ip = own.GetAddressBytes();
                var m = mask.GetAddressBytes();
                var broadcast = new IPAddress(ip.Select((b, i) => (byte)(b | ~m[i])).ToArray());
                return new WakeTarget(string.Join(":", adapter.Mac.Select(b => b.ToString("X2"))), broadcast.ToString());
            }
        }
        return null;
    }

    private static IEnumerable<AdapterAddresses> Adapters()
        => NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                        && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            .Select(n => new AdapterAddresses(n.GetPhysicalAddress().GetAddressBytes(),
                n.GetIPProperties().UnicastAddresses
                    .Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(u => (u.Address, u.IPv4Mask))
                    .ToList()));

    public static bool IsPrivate(IPAddress a)
    {
        var b = a.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
    }

    private static bool HasGateway(string nicName)
        => NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Name == nicName)
            ?.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork
                                                          && !g.Address.Equals(IPAddress.Any)) ?? false;
}
