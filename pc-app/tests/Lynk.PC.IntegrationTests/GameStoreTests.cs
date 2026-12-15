using Lynk.PC.Core;
using Lynk.PC.Infrastructure;

namespace Lynk.PC.IntegrationTests;

public sealed class GameStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lynk-games-" + Guid.NewGuid().ToString("N"));
    private string PathOf => Path.Combine(_dir, "games.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public async Task Round_trips_and_keeps_a_backup_of_the_previous_version()
    {
        var store = new JsonGameStore(PathOf);
        await store.SaveAsync([new GameEntry("1", "A", GameKind.Uri, "steam://1")]);
        await store.SaveAsync([new GameEntry("1", "A", GameKind.Uri, "steam://1"), new GameEntry("2", "B", GameKind.Executable, @"C:\b.exe", DateTimeOffset.UnixEpoch)]);

        var loaded = await store.LoadAsync();

        Assert.Equal(2, loaded.Count);
        Assert.Equal(GameKind.Executable, loaded[1].Kind);
        Assert.Equal(DateTimeOffset.UnixEpoch, loaded[1].LastPlayedAt);
        Assert.True(File.Exists(PathOf + ".bak"));
    }

    [Fact]
    public async Task Missing_file_is_an_empty_list()
        => Assert.Empty(await new JsonGameStore(PathOf).LoadAsync());

    [Fact]
    public async Task Corrupt_file_falls_back_to_the_backup()
    {
        var store = new JsonGameStore(PathOf);
        await store.SaveAsync([new GameEntry("1", "A", GameKind.Uri, "steam://1")]);
        await store.SaveAsync([new GameEntry("1", "A", GameKind.Uri, "steam://1")]);
        await File.WriteAllTextAsync(PathOf, "{ not json");

        Assert.Single(await store.LoadAsync());
    }

    [Fact]
    public async Task Corrupt_file_without_backup_is_moved_aside_and_treated_as_empty()
    {
        Directory.CreateDirectory(_dir);
        await File.WriteAllTextAsync(PathOf, "garbage");

        Assert.Empty(await new JsonGameStore(PathOf).LoadAsync());
        Assert.False(File.Exists(PathOf));
        Assert.Single(Directory.GetFiles(_dir, "games.json.corrupt-*"));
    }
}

public class ShellGameLauncherTests
{
    private static GameEntry Exe(string name) => new("1", name, GameKind.Executable, Path.Combine(Environment.SystemDirectory, name));

    [Fact]
    public async Task A_program_that_exits_cleanly_counts_as_started()
    {
        var outcome = await new ShellGameLauncher(TimeSpan.FromSeconds(5)).LaunchAsync(Exe("whoami.exe"), CancellationToken.None);

        Assert.IsType<LaunchOutcome.Started>(outcome);
    }

    [Fact]
    public async Task A_program_that_exits_with_an_error_counts_as_failed()
    {
        // where.exe with no arguments prints usage and exits with code 2.
        var outcome = await new ShellGameLauncher(TimeSpan.FromSeconds(5)).LaunchAsync(Exe("where.exe"), CancellationToken.None);

        Assert.Equal(new LaunchOutcome.Failed(LaunchErrorCodes.Failed), outcome);
    }

    [Fact]
    public async Task A_missing_program_is_a_failure_not_an_exception()
    {
        var game = new GameEntry("1", "x", GameKind.Executable, Path.Combine(Path.GetTempPath(), "lynk-does-not-exist.exe"));

        var outcome = await new ShellGameLauncher(TimeSpan.FromSeconds(1)).LaunchAsync(game, CancellationToken.None);

        Assert.Equal(new LaunchOutcome.Failed(LaunchErrorCodes.Failed), outcome);
    }
}
