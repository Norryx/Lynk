namespace Lynk.PC.Core;

public enum SleepOutcome { Accepted, NotAllowed, Busy }

/// <summary>
/// Putting the PC to sleep on a paired TV's request. Only with the owner's permission, never while a TV is streaming or
/// a game is starting, and only after a short delay so the answer still reaches the TV.
/// </summary>
public sealed class PcSleep(Func<bool> allowed, Func<bool> busy, Action suspend, Func<TimeSpan, Task>? delay = null)
{
    public static readonly TimeSpan Delay = TimeSpan.FromSeconds(2);

    private readonly Func<TimeSpan, Task> _delay = delay ?? Task.Delay;
    private int _pending;

    public bool Allowed => allowed();

    /// <summary>The scheduled sleep, completed when there is none.</summary>
    public Task Pending { get; private set; } = Task.CompletedTask;

    public SleepOutcome Request()
    {
        if (!allowed()) return SleepOutcome.NotAllowed;
        if (busy()) return SleepOutcome.Busy;
        if (Interlocked.Exchange(ref _pending, 1) == 0) Pending = SleepLaterAsync();
        return SleepOutcome.Accepted;
    }

    private async Task SleepLaterAsync()
    {
        try
        {
            await _delay(Delay).ConfigureAwait(false);
            // Asked again: the permission may have been withdrawn or a stream started meanwhile.
            if (allowed() && !busy()) suspend();
        }
        finally
        {
            Interlocked.Exchange(ref _pending, 0);
        }
    }
}
