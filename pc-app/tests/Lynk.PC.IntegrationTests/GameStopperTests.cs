using Lynk.PC.Core;
using Lynk.PC.Infrastructure;

namespace Lynk.PC.IntegrationTests;

public sealed class GameStopperTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lynk-stop-" + Guid.NewGuid().ToString("N"));
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class FakeProcesses : IProcessControl
    {
        public List<RunningProcess> Running { get; } = [];
        public HashSet<int> IgnoresClose { get; } = [];
        public HashSet<int> Unkillable { get; } = [];
        public List<string> Log { get; } = [];
        public IReadOnlyList<RunningProcess> List() => Running.ToList();
        public bool RequestClose(int id) { Log.Add("close:" + id); if (!IgnoresClose.Contains(id)) Running.RemoveAll(p => p.Id == id); return true; }
        public bool Kill(int id) { Log.Add("kill:" + id); if (Unkillable.Contains(id)) return false; Running.RemoveAll(p => p.Id == id); return true; }
        public bool IsRunning(int id) => Running.Any(p => p.Id == id);
    }

    private string SteamRoot(string installDir = "rocketleague")
    {
        var root = Path.Combine(_dir, "Steam");
        Directory.CreateDirectory(Path.Combine(root, "steamapps", "common", "rocketleague"));
        File.WriteAllText(Path.Combine(root, "steamapps", "appmanifest_7.acf"),
            $"\"appid\" \"7\"\n\"name\" \"RL\"\n\"StateFlags\" \"4\"\n\"installdir\" \"{installDir}\"");
        return root;
    }

    private static GameEntry Steam() => new("g", "RL", GameKind.Uri, "steam://rungameid/7", Source: "steam", ExternalId: "7");

    private GameStopper Stopper(FakeProcesses p, string? root = null)
        => new(new GameScanners.SteamGameFiles(root ?? SteamRoot()), p, TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(300));

    private string Game(string rel) => Path.Combine(_dir, "Steam", "steamapps", "common", "rocketleague", rel);

    [Fact]
    public async Task Programs_from_the_games_folder_are_asked_to_close_and_nothing_else_is_touched()
    {
        var p = new FakeProcesses();
        p.Running.Add(new RunningProcess(10, Game(@"Binaries\Win64\RocketLeague.exe"), 1));
        p.Running.Add(new RunningProcess(11, Path.Combine(_dir, "Steam", "steamapps", "common", "rocketleague2", "x.exe"), 1)); // similar name, other folder
        p.Running.Add(new RunningProcess(12, Path.Combine(_dir, "Steam", "steam.exe"), 1));
        p.Running.Add(new RunningProcess(13, null, 1));

        var result = await Stopper(p).StopAsync(Steam());

        Assert.Equal(GameStopResult.Stopped, result);
        Assert.Equal(["close:10"], p.Log);
        Assert.Equal([11, 12, 13], p.Running.Select(r => r.Id).Order());
    }

    [Fact]
    public void A_game_counts_as_running_only_while_a_program_from_its_folder_does()
    {
        var p = new FakeProcesses();
        var stopper = Stopper(p);
        p.Running.Add(new RunningProcess(12, Path.Combine(_dir, "Steam", "steam.exe"), 1));
        Assert.False(stopper.IsRunning(Steam()));

        p.Running.Add(new RunningProcess(10, Game("a.exe"), 1));
        Assert.True(stopper.IsRunning(Steam()));
        Assert.Null(stopper.IsRunning(new GameEntry("e", "E", GameKind.Uri, "com.example://run")));
    }

    private sealed class Windows : IWindowControl
    {
        public List<AppWindow> Open { get; } = [];
        public IReadOnlyList<AppWindow> List() => Open;
        public bool Focus(nint handle) => true;
        public AppWindow? Foreground() => null;
        public string ClassOf(nint handle) => "";
    }

    [Fact]
    public void A_game_whose_window_is_gone_while_it_still_runs_is_closing()
    {
        var p = new FakeProcesses();
        var windows = new Windows();
        var stopper = new GameStopper(new GameScanners.SteamGameFiles(SteamRoot()), p, windows: windows);
        Assert.False(stopper.IsClosing(Steam()));

        p.Running.Add(new RunningProcess(10, Game("a.exe"), 1));
        Assert.True(stopper.IsClosing(Steam()));

        windows.Open.Add(new AppWindow(1, 10));
        Assert.False(stopper.IsClosing(Steam()));
    }

    [Fact]
    public async Task A_game_that_ignores_the_close_request_is_ended()
    {
        var p = new FakeProcesses();
        p.Running.Add(new RunningProcess(10, Game("a.exe"), 1));
        p.IgnoresClose.Add(10);

        Assert.Equal(GameStopResult.Stopped, await Stopper(p).StopAsync(Steam()));
        Assert.Equal(["close:10", "kill:10"], p.Log);
    }

    [Fact]
    public async Task A_program_that_cannot_be_ended_is_a_failure()
    {
        var p = new FakeProcesses();
        p.Running.Add(new RunningProcess(10, Game("a.exe"), 1));
        p.IgnoresClose.Add(10);
        p.Unkillable.Add(10);

        Assert.Equal(GameStopResult.Failed, await Stopper(p).StopAsync(Steam()));
    }

    [Fact]
    public async Task Services_in_session_zero_are_left_alone_and_nothing_running_is_reported()
    {
        var p = new FakeProcesses();
        p.Running.Add(new RunningProcess(20, Game("EasyAntiCheat_EOS.exe"), 0));

        Assert.Equal(GameStopResult.NotRunning, await Stopper(p).StopAsync(Steam()));
        Assert.Empty(p.Log);
    }

    [Theory]
    [InlineData("")]
    [InlineData(@"..\Steam")]
    [InlineData(@"..\..")]
    [InlineData(@"C:\Windows")]
    public async Task A_manifest_that_points_outside_the_common_folder_stops_nothing(string installDir)
    {
        var p = new FakeProcesses();
        p.Running.Add(new RunningProcess(10, Path.Combine(_dir, "Steam", "steam.exe"), 1));
        p.Running.Add(new RunningProcess(11, @"C:\Windows\explorer.exe", 1));

        var result = await Stopper(p, SteamRoot(installDir)).StopAsync(Steam());

        Assert.Equal(GameStopResult.Unsupported, result);
        Assert.Empty(p.Log);
    }

    [Fact]
    public async Task A_program_added_by_path_is_matched_by_that_exact_program_not_its_folder()
    {
        var exe = Path.Combine(_dir, "Games", "Doom.exe");
        var p = new FakeProcesses();
        p.Running.Add(new RunningProcess(30, exe.ToUpperInvariant(), 1));
        p.Running.Add(new RunningProcess(31, Path.Combine(_dir, "Games", "Other.exe"), 1));
        var game = new GameEntry("d", "Doom", GameKind.Executable, exe);

        Assert.Equal(GameStopResult.Stopped, await Stopper(p).StopAsync(game));
        Assert.Equal(["close:30"], p.Log);
    }

    [Fact]
    public async Task A_launcher_link_of_an_unknown_launcher_is_unsupported()
    {
        var game = new GameEntry("e", "Control", GameKind.Uri, "com.epicgames.launcher://apps/a%3Ab%3Ac?action=launch", Source: "epic", ExternalId: "c");

        Assert.Equal(GameStopResult.Unsupported, await Stopper(new FakeProcesses()).StopAsync(game));
    }

    [Fact]
    public void The_install_folder_comes_from_the_manifest_inside_the_common_folder()
    {
        var files = new GameScanners.SteamGameFiles(SteamRoot());

        Assert.Equal(Path.Combine(_dir, "Steam", "steamapps", "common", "rocketleague"), files.InstallDirectory(Steam()));
        Assert.Null(files.InstallDirectory(Steam() with { ExternalId = "../7" }));
    }
}
