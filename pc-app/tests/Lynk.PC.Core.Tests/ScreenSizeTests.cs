using Lynk.PC.Core;

namespace Lynk.PC.Core.Tests;

public sealed class ScreenSizeTests
{
    [Theory]
    [InlineData("2400x1080")]
    [InlineData("3120x1440")]
    [InlineData("2208x1840")]
    public void A_real_screen_is_accepted(string text)
    {
        Assert.True(ScreenSize.TryParse(text, out var size));
        Assert.Equal(text, size.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2400")]
    [InlineData("1080x2400")]
    [InlineData("2401x1080")]
    [InlineData("99999x1080")]
    [InlineData("-2400x1080")]
    [InlineData("2400x1080x1")]
    [InlineData("2400x1080</width>")]
    public void Anything_else_is_not(string? text) => Assert.False(ScreenSize.TryParse(text, out _));

    [Fact]
    public void Only_a_new_size_is_announced()
    {
        var screens = new DeviceScreens();
        var changes = 0;
        screens.Changed += (_, _) => changes++;

        screens.Record("a", new ScreenSize(2400, 1080));
        screens.Record("a", new ScreenSize(2400, 1080));
        Assert.Equal(1, changes);
        screens.Record("a", new ScreenSize(2208, 1840));

        Assert.Equal(2, changes);
        Assert.Equal(new ScreenSize(2208, 1840), screens.Of("a"));
        Assert.Null(screens.Of("b"));
    }
}
