namespace Lynk.PC.Core.Tests;

public sealed class PcSleepTests
{
    private bool _allowed = true;
    private bool _busy;
    private int _slept;
    private readonly TaskCompletionSource _delay = new();

    private PcSleep Create() => new(() => _allowed, () => _busy, () => _slept++, _ => _delay.Task);

    [Fact]
    public async Task Sleeps_once_after_the_delay_however_often_asked()
    {
        var sleep = Create();
        Assert.Equal(SleepOutcome.Accepted, sleep.Request());
        Assert.Equal(SleepOutcome.Accepted, sleep.Request());
        Assert.Equal(0, _slept);

        _delay.SetResult();
        await sleep.Pending;
        Assert.Equal(1, _slept);
    }

    [Fact]
    public void Refuses_without_permission_or_while_busy()
    {
        _allowed = false;
        Assert.Equal(SleepOutcome.NotAllowed, Create().Request());
        _allowed = true;
        _busy = true;
        Assert.Equal(SleepOutcome.Busy, Create().Request());
        Assert.Equal(0, _slept);
    }

    [Fact]
    public async Task A_stream_that_starts_during_the_delay_cancels_it()
    {
        var sleep = Create();
        sleep.Request();
        _busy = true;
        _delay.SetResult();
        await sleep.Pending;
        Assert.Equal(0, _slept);
    }
}
