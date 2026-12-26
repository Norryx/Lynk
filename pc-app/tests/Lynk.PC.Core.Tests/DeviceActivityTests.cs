using System.Net;

namespace Lynk.PC.Core.Tests;

public sealed class DeviceActivityTests
{
    [Fact]
    public void Remembers_the_latest_address_and_unwraps_mapped_ipv4()
    {
        var activity = new DeviceActivity();
        Assert.Null(activity.Last("tv"));
        activity.Record("tv", IPAddress.Parse("192.168.1.5").MapToIPv6());
        activity.Record("other", null);
        Assert.Equal(IPAddress.Parse("192.168.1.5"), activity.Last("tv")!.Address);
        Assert.Null(activity.Last("other"));
    }
}
