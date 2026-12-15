using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Lynk.PC.Infrastructure;

public sealed record LanAddress(string InterfaceName, IPAddress Address);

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
