using System.Net;
using Lynk.PC.Core;
using Lynk.PC.Infrastructure;

namespace Lynk.PC.IntegrationTests;

public class WakeTargetTests
{
    private static AdapterAddresses Adapter(byte last, string address, string mask)
        => new([0x10, 0x20, 0x30, 0x40, 0x50, last], [(IPAddress.Parse(address), IPAddress.Parse(mask))]);

    private static readonly AdapterAddresses[] Adapters =
    [
        new([], [(IPAddress.Parse("10.64.0.2"), IPAddress.Parse("255.255.255.255"))]), // a VPN without a hardware address
        Adapter(0x01, "172.20.0.1", "255.255.240.0"),
        Adapter(0x02, "192.168.100.89", "255.255.255.0"),
    ];

    [Theory]
    [InlineData("192.168.100.89", "10:20:30:40:50:02", "192.168.100.255")]
    [InlineData("::ffff:172.20.0.1", "10:20:30:40:50:01", "172.20.15.255")]
    public void The_adapter_the_tv_reached_is_the_one_to_wake(string reachedAt, string mac, string broadcast)
        => Assert.Equal(new WakeTarget(mac, broadcast), NetworkInfo.WakeTargetFor(IPAddress.Parse(reachedAt), Adapters));

    [Theory]
    [InlineData("10.64.0.2")]
    [InlineData("192.168.1.1")]
    public void Without_a_matching_hardware_adapter_nothing_is_offered(string reachedAt)
        => Assert.Null(NetworkInfo.WakeTargetFor(IPAddress.Parse(reachedAt), Adapters));
}
