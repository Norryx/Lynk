using Lynk.PC.Core;

namespace Lynk.PC.Core.Tests;

public sealed class SetupGuideTests
{
    [Theory]
    [InlineData(false, 0, SetupStep.Streaming)]
    [InlineData(false, 2, SetupStep.Streaming)]
    [InlineData(true, 0, SetupStep.Device)]
    [InlineData(true, 1, SetupStep.Finish)]
    public void The_guide_starts_at_what_is_missing(bool ready, int devices, SetupStep expected)
        => Assert.Equal(expected, SetupGuide.Needed(ready, devices));

    [Fact]
    public void Only_streaming_cannot_be_skipped()
    {
        Assert.False(SetupGuide.CanLeave(SetupStep.Streaming, false));
        Assert.True(SetupGuide.CanLeave(SetupStep.Streaming, true));
        Assert.True(SetupGuide.CanLeave(SetupStep.Device, true));
    }
}
