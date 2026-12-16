using System.Text.Json;
using Lynk.PC.Core;
using Lynk.PC.Infrastructure;

namespace Lynk.PC.IntegrationTests;

public sealed class LauncherScannerTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lynk-launchers").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string Record(string id, string app, bool complete, string? pending = null, string executable = "game.exe")
        => JsonSerializer.Serialize(new
        {
            installationId = id,
            complete,
            dir = _dir,
            @namespace = "ns",
            itemId = "item",
            artifactId = app,
            pendingVersion = pending,
            launchExecutable = executable,
        });

    private GameScanResult Scan(params string[] records)
    {
        File.WriteAllLines(Path.Combine(_dir, "installations.jsonl"), records.Prepend("""{"version":1,"entries":1}"""));
        return new GameScanners.EpicScanner(dataDirectory: _dir, uninstallTitle: app => app == "Potoo" ? "Overcooked! 2" : null).Scan();
    }

    [Fact]
    public void The_last_record_of_an_installation_counts_and_a_half_written_line_is_skipped()
    {
        var result = Scan(Record("A1", "Potoo", complete: false), Record("A1", "Potoo", complete: true), "{\"installationId\":");

        var game = Assert.Single(result.Games);
        Assert.Equal("Overcooked! 2", game.Title);
        Assert.Equal("com.epicgames.launcher://apps/ns%3Aitem%3APotoo?action=launch&silent=true", game.Target);
        Assert.Null(game.Update);
        Assert.Equal(_dir, new GameScanners.EpicScanner(dataDirectory: _dir).InstallDirectory("Potoo"));
    }

    [Fact]
    public void A_game_being_updated_stays_listed_but_a_first_download_does_not()
    {
        Assert.NotNull(Assert.Single(Scan(Record("A1", "Potoo", complete: false, pending: "2")).Games).Update);
        Assert.Empty(Scan(Record("A1", "Potoo", complete: false)).Games);
    }

    [Fact]
    public void The_manifest_copy_decides_the_name_and_leaves_out_what_is_not_a_game()
    {
        var items = Directory.CreateDirectory(Path.Combine(_dir, "import-scan", "v1-items")).FullName;
        File.WriteAllText(Path.Combine(items, "A1.item"),
            """{"DisplayName":"A tool","AppName":"Potoo","CatalogNamespace":"ns","CatalogItemId":"item","AppCategories":["software"]}""");

        Assert.Empty(Scan(Record("A1", "Potoo", complete: true)).Games);
    }

    [Fact]
    public void A_rockstar_game_starts_through_its_starter_and_the_launcher_is_not_a_game()
    {
        var starter = Path.Combine(_dir, "PlayGTAV.exe");
        var game = GameScanners.ParseRockstarEntry("GTA V", "Rockstar Games", "\"u.exe\" -enableFullMode -uninstall=gta5_gen9",
            _dir, "\"C:\\x\\GTA5.exe\"", path => path == starter);

        Assert.Equal(new DiscoveredGame("rockstar", "gta5_gen9", "GTA V", GameKind.Executable, starter), game);
        Assert.Null(GameScanners.ParseRockstarEntry("Launcher", "Rockstar Games", "u.exe -uninstall=launcher", _dir, null, _ => true));
        Assert.Null(GameScanners.ParseRockstarEntry("Other", "Someone", "u.exe -uninstall=x", _dir, null, _ => true));

        var app = SunshineAppMapper.Map(new GameEntry("1", "GTA V", GameKind.Executable, starter, Source: "rockstar"));
        Assert.Null(app["cmd"]);
        Assert.NotNull(app["detached"]);
    }
}
