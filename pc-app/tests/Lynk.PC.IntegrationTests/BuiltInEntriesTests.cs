using Lynk.PC.Core;
using Lynk.PC.Infrastructure;

namespace Lynk.PC.IntegrationTests;

public sealed class BuiltInEntriesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lynk-builtin").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private sealed class NoProcesses : IProcessControl
    {
        public IReadOnlyList<RunningProcess> List() => [new(5, @"C:\Windows\explorer.exe", 1)];
        public bool RequestClose(int id) => throw new InvalidOperationException("nothing may be closed");
        public bool Kill(int id) => throw new InvalidOperationException("nothing may be ended");
        public bool IsRunning(int id) => true;
    }

    private static readonly GameEntry Desktop = new("d", "Windows desktop", GameKind.Desktop, "", null, "lynk", "desktop");
    private static readonly GameEntry BigPicture =
        new("b", "Steam Big Picture", GameKind.Uri, "steam://open/bigpicture", null, "lynk", "bigpicture");

    private GameStopper Stopper(Action<string>? open) =>
        new(new GameScanners.SteamGameFiles(_dir), new NoProcesses(), openLink: open);

    [Fact]
    public void Big_picture_is_offered_only_with_steam_and_the_desktop_always()
    {
        Assert.Equal(["desktop"], new GameScanners.BuiltInScanner(_dir).Scan().Games.Select(g => g.ExternalId));

        File.WriteAllText(Path.Combine(_dir, "steam.exe"), "");
        Assert.Equal(["bigpicture", "desktop"], new GameScanners.BuiltInScanner(_dir).Scan().Games.Select(g => g.ExternalId));
    }

    [Fact]
    public async Task They_get_into_the_library_can_be_hidden_and_stay_hidden()
    {
        File.WriteAllText(Path.Combine(_dir, "steam.exe"), "");
        var catalog = new GameCatalog(new JsonGameStore(Path.Combine(_dir, "games.json")));
        await catalog.ImportAsync([new GameScanners.BuiltInScanner(_dir).Scan()]);
        Assert.Equal(2, catalog.VisibleGames.Count);
        Assert.All(catalog.Games, g => Assert.True(catalog.IsLaunchable(g) && catalog.Revalidate(g)));

        await catalog.SetHiddenAsync(catalog.Games.Single(g => g.Kind == GameKind.Desktop).Id, true);
        Assert.False(await catalog.ImportAsync([new GameScanners.BuiltInScanner(_dir).Scan()]));

        var again = new GameCatalog(new JsonGameStore(Path.Combine(_dir, "games.json")));
        await again.LoadAsync();
        Assert.Equal("Big Picture (Steam)", Assert.Single(again.VisibleGames).Title);
    }

    [Fact]
    public async Task Big_picture_never_shares_a_name_with_the_streaming_hosts_own_entry_and_an_old_name_is_replaced()
    {
        File.WriteAllText(Path.Combine(_dir, "steam.exe"), "");
        var catalog = new GameCatalog(new JsonGameStore(Path.Combine(_dir, "games.json")));
        await catalog.ImportAsync([new GameScanResult("lynk", true,
            [new DiscoveredGame("lynk", "bigpicture", "Steam Big Picture", GameKind.Uri, "steam://open/bigpicture")])]);
        var id = Assert.Single(catalog.Games).Id;

        await catalog.ImportAsync([new GameScanners.BuiltInScanner(_dir).Scan()]);

        var entry = catalog.Games.Single(g => g.IsBigPicture);
        Assert.Equal(id, entry.Id);
        Assert.DoesNotContain(catalog.Games, g => g.Title.Equals("Steam Big Picture", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(catalog.Games, g => g.Title.Equals("Desktop", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class OneWindow(string title) : IWindowControl
    {
        public IReadOnlyList<AppWindow> List() => [new AppWindow(1, 7)];
        public bool Focus(nint handle) => false;
        public AppWindow? Foreground() => null;
        public string ClassOf(nint handle) => "SDL_app";
        public string TitleOf(nint handle) => title;
    }

    private sealed class OneProcess(string path) : IProcessControl
    {
        public IReadOnlyList<RunningProcess> List() => [new(7, path, 1)];
        public bool RequestClose(int id) => throw new InvalidOperationException("nothing may be closed");
        public bool Kill(int id) => throw new InvalidOperationException("nothing may be ended");
        public bool IsRunning(int id) => true;
    }

    [Theory]
    [InlineData(@"C:\Steam\bin\steamwebhelper.exe", "Steam \u2013 re\u017eim Big Picture", true)]
    [InlineData(@"C:\Steam\bin\steamwebhelper.exe", "Steam", false)] // its normal window; the link must not be opened for nothing
    [InlineData(@"C:\Browser\browser.exe", "Big Picture - Wikipedia", false)]
    public void Big_picture_is_closed_for_the_desktop_only_when_it_is_open(string path, string title, bool closes)
    {
        var opened = new List<string>();

        Assert.Equal(closes, new BigPictureView(new OneWindow(title), new OneProcess(path), opened.Add).CloseIfOpen());

        Assert.Equal(closes ? ["steam://close/bigpicture"] : [], opened);
    }

    [Fact]
    public async Task Ending_the_desktop_closes_nothing()
    {
        var opened = new List<string>();

        Assert.Equal(GameStopResult.NotRunning, await Stopper(opened.Add).StopAsync(Desktop));
        Assert.Null(Stopper(opened.Add).IsRunning(Desktop));
        Assert.Empty(opened);
    }

    [Fact]
    public async Task Ending_big_picture_leaves_steam_running()
    {
        var opened = new List<string>();

        Assert.Equal(GameStopResult.Stopped, await Stopper(opened.Add).StopAsync(BigPicture));
        Assert.Equal(["steam://close/bigpicture"], opened);
        Assert.Equal(GameStopResult.Failed,
            await Stopper(_ => throw new System.ComponentModel.Win32Exception()).StopAsync(BigPicture));
    }

    [Fact]
    public async Task Starting_the_desktop_starts_no_program() =>
        Assert.IsType<LaunchOutcome.Started>(await new ShellGameLauncher().LaunchAsync(Desktop, default));

    [Fact]
    public void Both_have_a_picture()
    {
        var artwork = new GameArtwork(new GameScanners.SteamGameFiles(_dir), new GameScanners.EpicScanner(dataDirectory: _dir));
        Assert.True(artwork.Has(Desktop));
        Assert.False(artwork.Has(BigPicture));

        File.Copy(Path.Combine(Environment.SystemDirectory, "notepad.exe"), Path.Combine(_dir, "steam.exe"));
        Assert.True(artwork.Has(BigPicture));
    }
}
