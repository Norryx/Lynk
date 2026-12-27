using System.Text.Json.Nodes;
using Lynk.PC.Core;

namespace Lynk.PC.Core.Tests;

public class GameValidatorTests
{
    private static GameValidationError V(string? title, GameKind kind, string? target, bool exists = true)
        => GameValidator.Validate(title, kind, target, _ => exists);

    [Fact]
    public void Accepts_an_existing_exe_and_allowed_launcher_links()
    {
        Assert.Equal(GameValidationError.None, V("Game", GameKind.Executable, @"C:\Games\x\game.exe"));
        Assert.Equal(GameValidationError.None, V("Game", GameKind.Executable, @"D:\a\b.LNK"));
        Assert.Equal(GameValidationError.None, V("Game", GameKind.Uri, "steam://rungameid/464920"));
        Assert.Equal(GameValidationError.None, V("Game", GameKind.Uri, "com.epicgames.launcher://apps/x?action=launch"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("bad\ttitle")]
    public void Rejects_bad_titles(string? title)
        => Assert.Equal(GameValidationError.InvalidTitle, V(title, GameKind.Uri, "steam://x"));

    [Fact]
    public void Rejects_a_title_over_the_limit()
        => Assert.Equal(GameValidationError.InvalidTitle, V(new string('a', 65), GameKind.Uri, "steam://x"));

    [Theory]
    [InlineData("game.exe")]
    [InlineData(@"..\game.exe")]
    [InlineData(@"\\server\share\game.exe")]
    [InlineData("")]
    [InlineData(null)]
    public void Rejects_relative_unc_and_empty_paths(string? path)
        => Assert.Equal(GameValidationError.PathNotAbsolute, V("G", GameKind.Executable, path));

    [Theory]
    [InlineData(@"C:\x\run.bat")]
    [InlineData(@"C:\x\run.cmd")]
    [InlineData(@"C:\x\run.ps1")]
    [InlineData(@"C:\x\run.js")]
    [InlineData(@"C:\x\noextension")]
    public void Rejects_scripts_and_other_file_types(string path)
        => Assert.Equal(GameValidationError.NotAnExecutable, V("G", GameKind.Executable, path));

    [Fact]
    public void Rejects_a_missing_file()
        => Assert.Equal(GameValidationError.FileNotFound, V("G", GameKind.Executable, @"C:\x\game.exe", exists: false));

    [Theory]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("http://example.com/x")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ms-msdt:/id PCWDiagnostic")]
    [InlineData("cmd://c")]
    public void Rejects_links_outside_the_allow_list(string uri)
        => Assert.NotEqual(GameValidationError.None, V("G", GameKind.Uri, uri));

    [Theory]
    [InlineData("not a uri")]
    [InlineData("steam://x\ny")]
    [InlineData("")]
    public void Rejects_malformed_links(string uri)
        => Assert.Equal(GameValidationError.InvalidUri, V("G", GameKind.Uri, uri));
}

public class GameCatalogTests
{
    private sealed class Store : IGameStore
    {
        public List<GameEntry> Saved { get; set; } = [];
        public bool Fail { get; set; }
        public Task<IReadOnlyList<GameEntry>> LoadAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<GameEntry>>(Saved.ToList());
        public Task SaveAsync(IReadOnlyList<GameEntry> games, CancellationToken ct = default)
        {
            if (Fail) throw new IOException("disk full");
            Saved = games.ToList();
            return Task.CompletedTask;
        }
    }

    private readonly Store _store = new();
    private GameCatalog Catalog(bool exists = true) => new(_store, _ => exists);

    [Fact]
    public async Task Add_persists_and_trims_and_assigns_an_id()
    {
        var catalog = Catalog();
        var (game, error) = await catalog.AddAsync("  Doom  ", GameKind.Executable, @"C:\g\doom.exe");

        Assert.Equal(GameValidationError.None, error);
        Assert.Equal("Doom", game!.Title);
        Assert.Matches("^[0-9a-f]{16}$", game.Id);
        Assert.Single(_store.Saved);
        Assert.Same(game, catalog.Find(game.Id));
    }

    [Fact]
    public async Task Invalid_entries_are_not_added_or_saved()
    {
        var catalog = Catalog();
        var (game, error) = await catalog.AddAsync("X", GameKind.Uri, "file:///c:/x");

        Assert.Null(game);
        Assert.Equal(GameValidationError.SchemeNotAllowed, error);
        Assert.Empty(catalog.Games);
        Assert.Empty(_store.Saved);
    }

    [Fact]
    public async Task Duplicate_targets_are_refused_ignoring_case()
    {
        var catalog = Catalog();
        await catalog.AddAsync("A", GameKind.Executable, @"C:\g\a.exe");
        var (game, error) = await catalog.AddAsync("B", GameKind.Executable, @"c:\G\A.EXE");

        Assert.Null(game);
        Assert.Equal(GameValidationError.Duplicate, error);
    }

    [Fact]
    public async Task Failed_save_leaves_the_catalog_unchanged()
    {
        var catalog = Catalog();
        _store.Fail = true;

        await Assert.ThrowsAsync<IOException>(() => catalog.AddAsync("A", GameKind.Uri, "steam://1"));

        Assert.Empty(catalog.Games);
    }

    [Fact]
    public async Task Remove_and_load_round_trip()
    {
        var catalog = Catalog();
        var (game, _) = await catalog.AddAsync("A", GameKind.Uri, "steam://1");
        Assert.True(await catalog.RemoveAsync(game!.Id));
        Assert.False(await catalog.RemoveAsync(game.Id));
        Assert.Empty(catalog.Games);

        _store.Saved = [game];
        var fresh = Catalog();
        await fresh.LoadAsync();
        Assert.Single(fresh.Games);
    }

    [Fact]
    public async Task A_program_that_disappeared_is_listed_but_not_launchable()
    {
        var exists = true;
        var catalog = new GameCatalog(_store, _ => exists);
        var (game, _) = await catalog.AddAsync("A", GameKind.Executable, @"C:\g\a.exe");
        Assert.True(catalog.IsLaunchable(game!));
        Assert.True(catalog.Revalidate(game!));

        exists = false;
        Assert.False(catalog.IsLaunchable(game!));
        Assert.False(catalog.Revalidate(game!));
        Assert.True(catalog.IsLaunchable(game! with { Kind = GameKind.Uri, Target = "steam://1" }));
    }

    [Fact]
    public async Task Changed_fires_for_add_remove_and_played()
    {
        var catalog = Catalog();
        var count = 0;
        catalog.Changed += (_, _) => count++;
        var (game, _) = await catalog.AddAsync("A", GameKind.Uri, "steam://1");
        await catalog.MarkPlayedAsync(game!.Id, DateTimeOffset.UnixEpoch);
        await catalog.RemoveAsync(game.Id);

        Assert.Equal(3, count);
    }
}

public class LaunchServiceTests
{
    private sealed class Store : IGameStore
    {
        public Task<IReadOnlyList<GameEntry>> LoadAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<GameEntry>>([]);
        public Task SaveAsync(IReadOnlyList<GameEntry> games, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class Launcher : IGameLauncher
    {
        public TaskCompletionSource<LaunchOutcome> Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Exception? Throw { get; set; }
        public int Calls { get; private set; }
        public Task<LaunchOutcome> LaunchAsync(GameEntry game, CancellationToken ct)
        {
            Calls++;
            return Throw is not null ? Task.FromException<LaunchOutcome>(Throw) : Gate.Task.WaitAsync(ct);
        }
    }

    private readonly Launcher _launcher = new();
    private HostState _host = HostState.Ready;
    private bool _fileExists = true;
    private GameCatalog _catalog = null!;

    private async Task<LaunchService> ServiceAsync(TimeSpan? timeout = null, GameKind kind = GameKind.Uri)
    {
        _catalog = new GameCatalog(new Store(), _ => _fileExists);
        await _catalog.AddAsync("Game", kind, kind == GameKind.Uri ? "steam://rungameid/1" : @"C:\g\game.exe");
        return new LaunchService(_catalog, _launcher, () => _host, timeout: timeout);
    }

    private static async Task<LaunchStatus> Settle(LaunchService s, string id)
    {
        for (var i = 0; i < 300; i++)
        {
            var status = s.Get(id)!;
            if (status.State != LaunchState.Launching) return status;
            await Task.Delay(10);
        }
        throw new TimeoutException();
    }

    [Fact]
    public async Task Unknown_or_null_game_ids_are_rejected()
    {
        var s = await ServiceAsync();
        Assert.Equal(LaunchRejection.GameNotFound, s.Start("nope").Rejection);
        Assert.Equal(LaunchRejection.GameNotFound, s.Start(null).Rejection);
        Assert.Equal(0, _launcher.Calls);
    }

    [Theory]
    [InlineData(HostState.Offline)]
    [InlineData(HostState.Starting)]
    [InlineData(HostState.Error)]
    public async Task Not_ready_host_rejects(HostState state)
    {
        var s = await ServiceAsync();
        _host = state;
        Assert.Equal(LaunchRejection.HostNotReady, s.Start(_catalog.Games[0].Id).Rejection);
    }

    [Fact]
    public async Task Streaming_host_is_busy()
    {
        var s = await ServiceAsync();
        _host = HostState.Streaming;
        Assert.Equal(LaunchRejection.Busy, s.Start(_catalog.Games[0].Id).Rejection);
    }

    [Fact]
    public async Task Started_becomes_running_and_marks_last_played()
    {
        var s = await ServiceAsync();
        var (status, _) = s.Start(_catalog.Games[0].Id);
        Assert.Equal(LaunchState.Launching, status!.State);

        _launcher.Gate.SetResult(new LaunchOutcome.Started());
        var done = await Settle(s, status.LaunchId);

        Assert.Equal(LaunchState.Running, done.State);
        Assert.Null(done.ErrorCode);
        Assert.NotNull(_catalog.Games[0].LastPlayedAt);
    }

    [Fact]
    public async Task Failure_is_reported_and_does_not_mark_played()
    {
        var s = await ServiceAsync();
        var (status, _) = s.Start(_catalog.Games[0].Id);
        _launcher.Gate.SetResult(new LaunchOutcome.Failed(LaunchErrorCodes.Failed));

        var done = await Settle(s, status!.LaunchId);

        Assert.Equal((LaunchState.Failed, "launch_failed"), (done.State, done.ErrorCode));
        Assert.Null(_catalog.Games[0].LastPlayedAt);
    }

    [Fact]
    public async Task A_launcher_that_throws_becomes_launch_failed()
    {
        var s = await ServiceAsync();
        _launcher.Throw = new InvalidOperationException("boom");
        var (status, _) = s.Start(_catalog.Games[0].Id);

        var done = await Settle(s, status!.LaunchId);

        Assert.Equal("launch_failed", done.ErrorCode);
    }

    [Fact]
    public async Task A_launcher_that_never_finishes_times_out()
    {
        var s = await ServiceAsync(timeout: TimeSpan.FromMilliseconds(100));
        var (status, _) = s.Start(_catalog.Games[0].Id);

        var done = await Settle(s, status!.LaunchId);

        Assert.Equal((LaunchState.Failed, "launch_timeout"), (done.State, done.ErrorCode));
    }

    [Fact]
    public async Task A_program_deleted_after_it_was_added_fails_as_unavailable_without_starting_anything()
    {
        var s = await ServiceAsync(kind: GameKind.Executable);
        _fileExists = false;
        var (status, _) = s.Start(_catalog.Games[0].Id);

        var done = await Settle(s, status!.LaunchId);

        Assert.Equal("game_unavailable", done.ErrorCode);
        Assert.Equal(0, _launcher.Calls);
    }

    [Fact]
    public async Task Busy_while_launching_and_free_again_afterwards()
    {
        var s = await ServiceAsync();
        var id = _catalog.Games[0].Id;
        var (first, _) = s.Start(id);
        Assert.Equal(LaunchRejection.Busy, s.Start(id).Rejection);

        _launcher.Gate.SetResult(new LaunchOutcome.Started());
        await Settle(s, first!.LaunchId);

        Assert.Equal(LaunchRejection.None, s.Start(id).Rejection);
    }

    [Fact]
    public async Task Old_launches_are_dropped_beyond_the_retention_limit()
    {
        var s = await ServiceAsync();
        _launcher.Gate.SetResult(new LaunchOutcome.Started());
        var ids = new List<string>();
        for (var i = 0; i < LaunchService.MaxRetained + 3; i++)
        {
            var (status, _) = s.Start(_catalog.Games[0].Id);
            ids.Add(status!.LaunchId);
            await Settle(s, status.LaunchId);
        }

        Assert.Null(s.Get(ids[0]));
        Assert.NotNull(s.Get(ids[^1]));
    }
}

public class SunshineAppMapperTests
{
    [Fact]
    public void The_desktop_has_no_command_so_nothing_is_started()
    {
        var app = SunshineAppMapper.Map(new GameEntry("1", "Windows desktop", GameKind.Desktop, "", Source: "lynk", ExternalId: "desktop"));

        Assert.Equal(["name", "uuid"], app.Select(p => p.Key));
    }

    [Fact]
    public void The_desktop_never_carries_something_to_run()
    {
        Assert.Equal(GameValidationError.None, GameValidator.Validate("Desktop", GameKind.Desktop, ""));
        Assert.NotEqual(GameValidationError.None, GameValidator.Validate("Desktop", GameKind.Desktop, @"C:\Windows\System32\cmd.exe"));
        Assert.NotEqual(GameValidationError.None, GameValidator.Validate("Desktop", GameKind.Desktop, null));
    }

    [Fact]
    public void Executable_maps_to_cmd_and_working_dir()
    {
        var app = SunshineAppMapper.Map(new GameEntry("1", "Doom", GameKind.Executable, @"C:\Games\Doom\doom.exe"));

        Assert.Equal("Doom", (string?)app["name"]);
        Assert.Equal("\"C:\\Games\\Doom\\doom.exe\"", (string?)app["cmd"]);
        Assert.Equal(@"C:\Games\Doom", (string?)app["working-dir"]);
        Assert.Null(app["detached"]);
    }

    [Fact]
    public void Launcher_link_maps_to_a_detached_command()
    {
        var app = SunshineAppMapper.Map(new GameEntry("2", "Mars", GameKind.Uri, "steam://rungameid/464920"));

        Assert.Equal("steam://rungameid/464920", (string?)app["detached"]![0]);
        Assert.Null(app["cmd"]);
    }

    [Fact]
    public void Apps_json_has_the_sunshine_top_level_shape()
    {
        var json = JsonNode.Parse(SunshineAppMapper.ToAppsJson(
        [
            new GameEntry("1", "A", GameKind.Uri, "steam://1"),
            new GameEntry("2", "B", GameKind.Executable, @"C:\b\b.exe"),
        ]))!;

        Assert.Equal(2, json["apps"]!.AsArray().Count);
        Assert.NotNull(json["env"]);
    }
}
