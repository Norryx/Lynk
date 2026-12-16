using Lynk.PC.Infrastructure;

namespace Lynk.PC.IntegrationTests;

public sealed class LinkSpeedTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lynk-link-" + Guid.NewGuid().ToString("N"));
    private string Conf => SunshineConfigurator.ConfigPath(_dir);

    public LinkSpeedTests() => Directory.CreateDirectory(Path.GetDirectoryName(Conf)!);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private Task<ConfigureResult> Configure(int? mbps) => new SunshineConfigurator(_dir,
        (_, _, _) => Task.FromResult(0), _ => Task.FromResult(true), linkSpeedMbps: mbps).ConfigureAsync("lynk", "x");

    [Theory]
    [InlineData(100, 100)]
    [InlineData(1, LinkSpeed.Min)]
    [InlineData(1_000_000, LinkSpeed.Max)]
    public async Task A_chosen_speed_is_written_within_the_hosts_range(int chosen, int written)
    {
        Assert.Equal(ConfigureResult.Ok, await Configure(chosen));
        Assert.Equal(written, LinkSpeed.Read(_dir));
    }

    [Fact]
    public async Task Without_a_choice_a_value_set_by_hand_stays()
    {
        File.WriteAllText(Conf, "video_link_speed_mbps = 300\n");
        await Configure(null);
        Assert.Equal(300, LinkSpeed.Read(_dir));
    }

    [Fact]
    public void A_host_without_the_setting_is_recognised()
    {
        var exe = Path.Combine(_dir, "sunshine.exe");
        Assert.False(LinkSpeed.IsSupported(_dir));
        File.WriteAllText(exe, "official build");
        Assert.False(LinkSpeed.IsSupported(_dir));
        File.WriteAllText(exe, "xx video_link_speed_mbps xx");
        Assert.True(LinkSpeed.IsSupported(_dir));
    }

    [Theory]
    [InlineData(ElevatedSetupOutcome.Done, 1000)]
    [InlineData(ElevatedSetupOutcome.ControllerDriverFailed, 1000)]
    [InlineData(ElevatedSetupOutcome.Cancelled, null)]
    [InlineData(ElevatedSetupOutcome.Failed, null)]
    public async Task A_choice_is_kept_only_when_it_was_applied(ElevatedSetupOutcome outcome, int? kept)
    {
        var paths = new AppPaths(_dir);
        var host = new StreamingHost(paths, () => new SunshineStatus(true, "1", _dir, null));

        Assert.Equal(outcome, await host.ApplyLinkSpeedAsync(1000, () => Task.FromResult(outcome)));

        Assert.Equal(kept, new StreamingStateStore(paths.StreamingStateFile).Load().LinkSpeedMbps);
    }
}
