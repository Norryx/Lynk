using Lynk.PC.Core;
using Lynk.PC.Infrastructure;

namespace Lynk.PC.IntegrationTests;

public sealed class GameFocuserTests
{
    private const string Exe = @"C:\Games\x\game.exe";
    private static readonly GameEntry Game = new("g", "X", GameKind.Executable, Exe);

    private sealed class FakeProcesses : IProcessControl
    {
        public List<RunningProcess> Running { get; } = [new(10, Exe, 1), new(11, @"C:\other.exe", 1)];
        public IReadOnlyList<RunningProcess> List() => Running;
        public bool RequestClose(int id) => false;
        public bool Kill(int id) => false;
        public bool IsRunning(int id) => true;
    }

    private sealed class FakeWindows : IWindowControl
    {
        public IReadOnlyList<AppWindow> Open { get; set; } = [];
        public int Refusals { get; set; }
        public int Attempts { get; private set; }
        public List<nint> Focused { get; } = [];
        public IReadOnlyList<AppWindow> List() => Open;
        public AppWindow? Front { get; set; }
        public string FrontClassName { get; set; } = "";
        public AppWindow? Foreground() => Front;
        public Dictionary<nint, string> Classes { get; } = [];
        public string ClassOf(nint handle) => Classes.GetValueOrDefault(handle) ?? (handle == Front?.Handle ? FrontClassName : "Game");
        public bool Focus(nint handle)
        {
            if (Attempts++ < Refusals) return false;
            Focused.Add(handle);
            Front = Open.First(w => w.Handle == handle);
            return true;
        }
    }

    private static GameFocuser Focuser(FakeWindows windows) => new(new GameScanners.SteamGameFiles(@"C:\no-steam"),
        new FakeProcesses(), windows);

    private static void Look(GameFocuser focuser, int times)
    {
        for (var i = 0; i < times; i++) focuser.Check([Game]);
    }

    [Fact]
    public void A_new_game_window_is_focused_once_and_other_programs_are_left_alone()
    {
        var windows = new FakeWindows();
        var focuser = Focuser(windows);
        Look(focuser, 1);
        windows.Open = [new(2, 11), new(1, 10)];
        Look(focuser, 3);

        Assert.Equal([(nint)1], windows.Focused);
    }

    [Fact]
    public void A_window_that_was_already_open_keeps_its_place()
    {
        var windows = new FakeWindows { Open = [new(1, 10)] };
        Look(Focuser(windows), 3);

        Assert.Empty(windows.Focused);
    }

    [Fact]
    public void The_window_that_replaces_a_splash_screen_is_focused_too()
    {
        var windows = new FakeWindows();
        var focuser = Focuser(windows);
        Look(focuser, 1);
        windows.Open = [new(1, 10)];
        Look(focuser, 1);
        windows.Open = [new(2, 10)];
        Look(focuser, 1);

        Assert.Equal([(nint)1, 2], windows.Focused);
    }

    [Fact]
    public void A_window_that_loses_the_front_right_away_is_taken_back_only_for_a_while()
    {
        var windows = new FakeWindows();
        var focuser = Focuser(windows);
        Look(focuser, 1);
        windows.Open = [new(1, 10)];
        Look(focuser, 1);
        windows.Front = new(9, 11);
        Look(focuser, 1);
        Assert.Equal([(nint)1, 1], windows.Focused);

        Look(focuser, GameFocuser.HoldLooks);
        windows.Front = new(9, 11);
        Look(focuser, 3);
        Assert.Equal([(nint)1, 1], windows.Focused);
    }

    [Theory]
    [InlineData(10, "Dialog")]
    [InlineData(11, "XamlExplorerHostIslandWindow")]
    public void The_games_own_window_and_Task_View_keep_the_front(int process, string windowClass)
    {
        var windows = new FakeWindows();
        var focuser = Focuser(windows);
        Look(focuser, 1);
        windows.Open = [new(1, 10)];
        Look(focuser, 1);
        windows.Front = new(9, process);
        windows.FrontClassName = windowClass;
        Look(focuser, 3);

        Assert.Equal([(nint)1], windows.Focused);
    }

    [Fact]
    public void A_helper_window_of_the_game_does_not_take_the_front_from_it()
    {
        var windows = new FakeWindows();
        var focuser = Focuser(windows);
        Look(focuser, 1);
        windows.Open = [new(1, 10)];
        Look(focuser, 1);
        windows.Classes[2] = "D3DProxyWindow";
        windows.Open = [new(1, 10), new(2, 10)];
        Look(focuser, 3);

        Assert.Equal([(nint)1], windows.Focused);
    }

    [Fact]
    public void A_refused_focus_is_tried_again_but_not_for_ever()
    {
        var windows = new FakeWindows { Refusals = int.MaxValue };
        var focuser = Focuser(windows);
        Look(focuser, 1);
        windows.Open = [new(1, 10)];
        Look(focuser, GameFocuser.MaxAttempts + 5);

        Assert.Equal(GameFocuser.MaxAttempts, windows.Attempts);
    }

    [Fact]
    public void A_running_game_is_focused_again_when_a_tv_connects()
    {
        var connected = false;
        var windows = new FakeWindows { Open = [new(1, 10)] };
        var focuser = new GameFocuser(new GameScanners.SteamGameFiles(@"C:\no-steam"), new FakeProcesses(), windows,
            tvConnected: () => connected);
        Look(focuser, 2);
        connected = true;
        Look(focuser, 1);

        Assert.Equal([(nint)1], windows.Focused);
    }

    [Fact]
    public void Only_connections_logged_after_the_first_look_count()
    {
        var dir = Directory.CreateTempSubdirectory("lynk-log-").FullName;
        try
        {
            var log = Path.Combine(Directory.CreateDirectory(Path.Combine(dir, "config")).FullName, "sunshine.log");
            File.WriteAllText(log, "Info: CLIENT CONNECTED\n");
            var connections = new StreamConnections(() => dir);

            Assert.False(connections.Any());
            File.AppendAllText(log, "Info: CLIENT DISCONNECTED\nInfo: CLIENT CONN");
            Assert.False(connections.Any());
            File.AppendAllText(log, "ECTED\n");
            Assert.True(connections.Any());
            Assert.False(connections.Any());
            File.WriteAllText(log, "CLIENT CONNECTED\n"); // the host restarted and began a new log
            Assert.True(connections.Any());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData("XamlExplorerHostIslandWindow", true)]
    [InlineData("Chrome_WidgetWin_1", false)]
    public void Only_system_overlays_are_closed_first(string windowClass, bool overlay)
        => Assert.Equal(overlay, WindowsWindowControl.IsShellOverlay(windowClass));

    [Fact]
    public void The_input_structure_has_the_size_Windows_expects()
        => Assert.Equal(Environment.Is64BitProcess ? 40 : 28, WindowsWindowControl.InputSize);
}
