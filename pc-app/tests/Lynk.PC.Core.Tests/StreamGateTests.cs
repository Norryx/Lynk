namespace Lynk.PC.Core.Tests;

public sealed class StreamGateTests
{
    private readonly FakeTime _time = new();
    private bool _streaming;

    private StreamGate Create() => new(() => _streaming, _time, TimeSpan.FromSeconds(30));

    [Fact]
    public void A_second_device_is_refused_while_the_first_streams_and_the_first_may_come_back()
    {
        var gate = Create();
        Assert.True(gate.TryBegin("tv"));
        _streaming = true;
        _time.Advance(TimeSpan.FromHours(2));

        Assert.False(gate.TryBegin("phone"));
        Assert.False(gate.Allows("phone"));
        Assert.True(gate.TryBegin("tv"));
    }

    [Fact]
    public void The_stream_is_free_as_soon_as_the_host_ends_it()
    {
        var gate = Create();
        gate.TryBegin("tv");
        _streaming = true;
        _time.Advance(TimeSpan.FromMinutes(5));
        _streaming = false;

        Assert.True(gate.TryBegin("phone"));
        Assert.False(gate.Allows("tv"));
    }

    [Fact]
    public void Two_devices_starting_together_do_not_both_get_it_and_a_failed_start_lets_go()
    {
        var gate = Create();
        Assert.True(gate.TryBegin("tv"));
        Assert.False(gate.TryBegin("phone"));

        _time.Advance(TimeSpan.FromSeconds(31));
        Assert.True(gate.TryBegin("phone"));
    }

    [Fact]
    public void A_running_stream_nobody_asked_for_belongs_to_somebody_else()
    {
        _streaming = true;
        Assert.False(Create().TryBegin("phone"));
    }
}
