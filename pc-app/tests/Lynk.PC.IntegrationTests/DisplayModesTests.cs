using Lynk.PC.Infrastructure;

namespace Lynk.PC.IntegrationTests;

public sealed class DisplayModesTests
{
    [Fact]
    public void An_ultrawide_screen_without_a_4k_mode_stops_at_1440p()
        => Assert.Equal(1440, DisplayModes.Largest([(3440, 1440), (2560, 1440), (1920, 1080)]));

    [Fact]
    public void A_4k_screen_offers_4k() => Assert.Equal(2160, DisplayModes.Largest([(1920, 1080), (3840, 2160)]));

    [Fact]
    public void A_screen_with_none_of_the_sizes_is_unknown() => Assert.Null(DisplayModes.Largest([(1280, 720)]));

    [Fact]
    public void The_real_screen_can_be_asked() => Assert.True(DisplayModes.MaxVideoHeight() is null or 1080 or 1440 or 2160);
}
