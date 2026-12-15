using Lynk.PC.Core;

namespace Lynk.PC.Core.Tests;

public class AppVersionInfoTests
{
    [Fact]
    public void From_reads_assembly_and_exposes_api_version()
    {
        var info = AppVersionInfo.From(typeof(AppVersionInfo).Assembly);
        Assert.False(string.IsNullOrWhiteSpace(info.Version));
        Assert.StartsWith(info.Version, info.InformationalVersion);
        Assert.Equal(AppVersionInfo.CurrentApiVersion, info.ApiVersion);
    }

    [Fact]
    public void Api_default_port_avoids_sunshine_range()
    {
        int port = ApiDefaults.Port;
        Assert.False(port is >= 47984 and <= 48010);
    }
}
