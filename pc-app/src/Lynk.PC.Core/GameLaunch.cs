namespace Lynk.PC.Core;

/// <summary>Result of asking the operating system to start a game.</summary>
public abstract record LaunchOutcome
{
    /// <summary>The start was accepted: a link was handed to the shell, or the program is alive or exited cleanly.</summary>
    public sealed record Started : LaunchOutcome;

    /// <summary>The start threw, or the program exited with an error right away. <see cref="Code"/> is a wire error code.</summary>
    public sealed record Failed(string Code) : LaunchOutcome;
}

public interface IGameLauncher
{
    /// <summary>
    /// Starts <paramref name="game"/> in the interactive user session. "Started" never means a game
    /// window is visible: launchers and stubs often exit at once by design.
    /// </summary>
    Task<LaunchOutcome> LaunchAsync(GameEntry game, CancellationToken cancellationToken);
}

public enum LaunchState { Launching, Running, Failed }

public static class LaunchErrorCodes
{
    public const string Failed = "launch_failed";
    public const string Timeout = "launch_timeout";
    public const string Unavailable = "game_unavailable";
}

public sealed record LaunchStatus(string LaunchId, string GameId, LaunchState State, string? ErrorCode)
{
    public static string StateName(LaunchState state) => state switch
    {
        LaunchState.Launching => "launching",
        LaunchState.Running => "running",
        _ => "failed",
    };
}

public enum LaunchRejection { None, GameNotFound, HostNotReady, Busy }

public sealed class LaunchService
{
    public const int MaxRetained = 20;
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);

    private readonly GameCatalog _catalog;
    private readonly IGameLauncher _launcher;
    private readonly Func<HostState> _hostState;
    private readonly TimeProvider _time;
    private readonly TimeSpan _timeout;
    private readonly object _lock = new();
    private readonly List<LaunchStatus> _launches = [];

    public LaunchService(GameCatalog catalog, IGameLauncher launcher, Func<HostState> hostState,
        TimeProvider? time = null, TimeSpan? timeout = null)
    {
        _catalog = catalog;
        _launcher = launcher;
        _hostState = hostState;
        _time = time ?? TimeProvider.System;
        _timeout = timeout ?? DefaultTimeout;
    }

    public event EventHandler<LaunchStatus>? Changed;

    /// <summary>True while a launch this service began is still starting.</summary>
    public bool IsLaunching
    {
        get { lock (_lock) return _launches.Any(l => l.State == LaunchState.Launching); }
    }

    public LaunchStatus? Get(string launchId)
    {
        lock (_lock)
        {
            return _launches.FirstOrDefault(l => l.LaunchId == launchId);
        }
    }

    /// <summary>
    /// Begins a launch of a catalog entry. Only the id comes from the caller; the program or link
    /// to start is looked up in the PC's own catalog. Returns immediately; poll <see cref="Get"/>.
    /// </summary>
    public (LaunchStatus? Status, LaunchRejection Rejection) Start(string? gameId)
    {
        var game = _catalog.Find(gameId);
        if (game is null)
        {
            return (null, LaunchRejection.GameNotFound);
        }

        var host = _hostState();
        if (host == HostState.Streaming)
        {
            return (null, LaunchRejection.Busy);
        }
        if (host != HostState.Ready)
        {
            return (null, LaunchRejection.HostNotReady);
        }

        LaunchStatus status;
        lock (_lock)
        {
            if (_launches.Any(l => l.State == LaunchState.Launching))
            {
                return (null, LaunchRejection.Busy);
            }

            status = new LaunchStatus(Guid.NewGuid().ToString("N"), game.Id, LaunchState.Launching, null);
            _launches.Add(status);
            if (_launches.Count > MaxRetained)
            {
                _launches.RemoveAt(0);
            }
        }

        _ = RunAsync(game, status);
        return (status, LaunchRejection.None);
    }

    private async Task RunAsync(GameEntry game, LaunchStatus status)
    {
        LaunchStatus final;
        try
        {
            // Re-check at launch time: the file may have been removed or replaced since it was added.
            if (!_catalog.Revalidate(game))
            {
                final = status with { State = LaunchState.Failed, ErrorCode = LaunchErrorCodes.Unavailable };
            }
            else
            {
                using var cts = new CancellationTokenSource(_timeout, _time);
                try
                {
                    var outcome = await _launcher.LaunchAsync(game, cts.Token).ConfigureAwait(false);
                    final = outcome switch
                    {
                        LaunchOutcome.Started => status with { State = LaunchState.Running },
                        LaunchOutcome.Failed f => status with { State = LaunchState.Failed, ErrorCode = f.Code },
                        _ => status with { State = LaunchState.Failed, ErrorCode = LaunchErrorCodes.Failed },
                    };
                }
                catch (OperationCanceledException)
                {
                    final = status with { State = LaunchState.Failed, ErrorCode = LaunchErrorCodes.Timeout };
                }
            }
        }
        catch (Exception)
        {
            final = status with { State = LaunchState.Failed, ErrorCode = LaunchErrorCodes.Failed };
        }

        lock (_lock)
        {
            var i = _launches.FindIndex(l => l.LaunchId == status.LaunchId);
            if (i >= 0)
            {
                _launches[i] = final;
            }
        }

        if (final.State == LaunchState.Running)
        {
            try { await _catalog.MarkPlayedAsync(game.Id, _time.GetUtcNow()).ConfigureAwait(false); }
            catch (IOException) { /* a failed timestamp write must not turn a started game into a failure */ }
        }
        Changed?.Invoke(this, final);
    }
}
