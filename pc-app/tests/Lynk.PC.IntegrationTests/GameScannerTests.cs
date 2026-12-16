using Lynk.PC.Core;
using Lynk.PC.Infrastructure;

namespace Lynk.PC.IntegrationTests;

public sealed class GameScannerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lynk-scan-" + Guid.NewGuid().ToString("N"));

    public GameScannerTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private const string HadesAcf = "\"AppState\"\n{\n\t\"appid\"\t\t\"1145360\"\n\t\"name\"\t\t\"Hades\"\n\t\"StateFlags\"\t\t\"4\"\n\t\"UserConfig\"\n\t{\n\t\t\"name\"\t\t\"ignored\"\n\t}\n}\n";

    [Fact]
    public void A_steam_manifest_becomes_a_launcher_link()
    {
        var game = GameScanners.ParseSteamManifest(HadesAcf)!;

        Assert.Equal(new DiscoveredGame("steam", "1145360", "Hades", GameKind.Uri, "steam://rungameid/1145360"), game);
        Assert.Equal(GameValidationError.None, GameValidator.Validate(game.Title, game.Kind, game.Target));
    }

    [Theory]
    [InlineData("\"appid\" \"5\"\n\"name\" \"Half\"\n\"StateFlags\" \"1026\"")] // updating
    [InlineData("\"appid\" \"228980\"\n\"name\" \"Steamworks Common Redistributables\"\n\"StateFlags\" \"4\"")]
    [InlineData("\"appid\" \"1493710\"\n\"name\" \"Proton Experimental\"\n\"StateFlags\" \"4\"")]
    [InlineData("\"appid\" \"12x\"\n\"name\" \"Bad id\"\n\"StateFlags\" \"4\"")]
    [InlineData("\"name\" \"No id\"\n\"StateFlags\" \"4\"")]
    public void Tools_unfinished_installs_and_broken_manifests_are_skipped(string acf)
        => Assert.Null(GameScanners.ParseSteamManifest(acf));

    [Fact]
    public void Steam_libraries_are_read_from_the_vdf_with_escaped_paths()
    {
        var vdf = "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\n\t\t\"apps\"\n\t\t{\n\t\t\t\"1\"\t\t\"2\"\n\t\t}\n\t}\n\t\"1\"\n\t{\n\t\t\"path\"\t\t\"D:\\\\SteamLibrary\"\n\t}\n}\n";

        Assert.Equal([@"C:\Program Files (x86)\Steam", @"D:\SteamLibrary"], GameScanners.ParseSteamLibraries(vdf));
    }

    [Fact]
    public void The_steam_scanner_reads_every_library_and_survives_a_missing_one()
    {
        var root = Path.Combine(_dir, "Steam");
        var second = Path.Combine(_dir, "Second");
        Directory.CreateDirectory(Path.Combine(root, "steamapps"));
        Directory.CreateDirectory(Path.Combine(second, "steamapps"));
        File.WriteAllText(Path.Combine(root, "steamapps", "appmanifest_1145360.acf"), HadesAcf);
        File.WriteAllText(Path.Combine(second, "steamapps", "appmanifest_7.acf"), HadesAcf.Replace("1145360", "7").Replace("Hades", "Doom"));
        File.WriteAllText(Path.Combine(root, "steamapps", "libraryfolders.vdf"),
            $"\"libraryfolders\"\n{{\n\"0\"\n{{\n\"path\" \"{second.Replace("\\", "\\\\")}\"\n}}\n\"1\"\n{{\n\"path\" \"{Path.Combine(_dir, "Unplugged").Replace("\\", "\\\\")}\"\n}}\n}}\n");

        var result = new GameScanners.SteamScanner(steamRoot: root).Scan();

        Assert.True(result.Available);
        Assert.Equal(["Doom", "Hades"], result.Games.Select(g => g.Title).Order());
    }

    [Fact]
    public void Steam_that_is_not_installed_is_unavailable()
        => Assert.False(new GameScanners.SteamScanner(steamRoot: Path.Combine(_dir, "nope")).Scan().Available);

    private const string EpicItem = """
        {"DisplayName":"Control","AppName":"Calluna","CatalogNamespace":"ns1","CatalogItemId":"item1",
         "AppCategories":["public","games","applications"],"bIsIncompleteInstall":false}
        """;

    [Fact]
    public void An_epic_manifest_becomes_a_launcher_link_the_validator_accepts()
    {
        var game = GameScanners.ParseEpicManifest(EpicItem)!;

        Assert.Equal("Control", game.Title);
        Assert.Equal("Calluna", game.ExternalId);
        Assert.Equal("com.epicgames.launcher://apps/ns1%3Aitem1%3ACalluna?action=launch&silent=true", game.Target);
        Assert.Equal(GameValidationError.None, GameValidator.Validate(game.Title, game.Kind, game.Target));
    }

    [Theory]
    [InlineData("""{"DisplayName":"DLC","AppName":"d","CatalogNamespace":"n","CatalogItemId":"i","AppCategories":["public","addons"]}""")]
    [InlineData("""{"DisplayName":"Add-on","AppName":"d","MainGameAppName":"other","CatalogNamespace":"n","CatalogItemId":"i","AppCategories":["games"]}""")]
    [InlineData("""{"DisplayName":"Half","AppName":"d","CatalogNamespace":"n","CatalogItemId":"i","AppCategories":["games"],"bIsIncompleteInstall":true}""")]
    [InlineData("""{"DisplayName":"No ids","AppCategories":["games"]}""")]
    public void Epic_add_ons_unfinished_installs_and_incomplete_manifests_are_skipped(string json)
        => Assert.Null(GameScanners.ParseEpicManifest(json));

    [Fact]
    public void Epic_ids_with_odd_characters_cannot_break_out_of_the_link()
    {
        var game = GameScanners.ParseEpicManifest(EpicItem.Replace("ns1", "a b&c=d"))!;

        Assert.Equal("com.epicgames.launcher://apps/a%20b%26c%3Dd%3Aitem1%3ACalluna?action=launch&silent=true", game.Target);
    }

    [Fact]
    public void The_epic_scanner_reads_item_files_and_ignores_a_corrupt_one()
    {
        File.WriteAllText(Path.Combine(_dir, "a.item"), EpicItem);
        File.WriteAllText(Path.Combine(_dir, "b.item"), "{ not json");

        var result = new GameScanners.EpicScanner(manifestDirectory: _dir).Scan();

        Assert.True(result.Available);
        Assert.Equal(["Control"], result.Games.Select(g => g.Title));
    }

    [Fact]
    public void Epic_that_is_not_installed_is_unavailable()
        => Assert.False(new GameScanners.EpicScanner(manifestDirectory: Path.Combine(_dir, "nope")).Scan().Available);

    [Fact]
    public void A_gog_entry_needs_id_name_and_program()
    {
        Assert.Equal(new DiscoveredGame("gog", "1", "Witcher", GameKind.Executable, @"C:\GOG\w.exe"), GameScanners.ParseGogEntry("1", "Witcher", @"C:\GOG\w.exe"));
        Assert.Null(GameScanners.ParseGogEntry("1", "Witcher", null));
        Assert.Null(GameScanners.ParseGogEntry("", "Witcher", @"C:\GOG\w.exe"));
    }

    [Fact]
    public void A_scanner_that_throws_reports_itself_unavailable_instead_of_failing_the_rest()
    {
        var results = GameScanners.ScanAll([new Throwing(), new SteamStub()]);

        Assert.False(results[0].Available);
        Assert.True(results[1].Available);
    }

    [Fact]
    public void A_steam_update_in_progress_reports_combined_progress()
    {
        var acf = "\"appid\" \"252950\"\n\"name\" \"Rocket League\"\n\"StateFlags\" \"1030\"\n\"BytesToDownload\" \"4000\"\n\"BytesDownloaded\" \"1000\"\n\"BytesToStage\" \"6000\"\n\"BytesStaged\" \"1500\"";

        var game = GameScanners.ParseSteamManifest(acf)!;

        Assert.Equal(new GameUpdate(25, false), game.Update);
    }

    [Fact]
    public void A_paused_update_is_reported_and_a_pending_one_is_not_an_update_in_progress()
    {
        var paused = GameScanners.ParseSteamManifest("\"appid\" \"1\"\n\"name\" \"A\"\n\"StateFlags\" \"518\"")!;
        Assert.True(paused.Update!.Paused);
        Assert.Null(paused.Update.Percent);

        var pending = GameScanners.ParseSteamManifest("\"appid\" \"1\"\n\"name\" \"A\"\n\"StateFlags\" \"6\"")!;
        Assert.Equal(new GameUpdate(null, Pending: true), pending.Update); // Steam starts it when the game is started
        Assert.Null(GameScanners.ParseSteamManifest(HadesAcf)!.Update);
    }

    private static GameEntry SteamEntry(string id) => new("g", "G", GameKind.Uri, "steam://rungameid/" + id, Source: "steam", ExternalId: id);

    private string SteamWith(string id, string flags, long done)
    {
        var root = Path.Combine(_dir, "SteamLive");
        Directory.CreateDirectory(Path.Combine(root, "steamapps"));
        File.WriteAllText(Path.Combine(root, "steamapps", $"appmanifest_{id}.acf"),
            $"\"appid\" \"{id}\"\n\"name\" \"G\"\n\"StateFlags\" \"{flags}\"\n\"BytesToDownload\" \"100\"\n\"BytesDownloaded\" \"{done}\"\n\"BytesToStage\" \"0\"\n\"BytesStaged\" \"0\"");
        return root;
    }

    [Fact]
    public void The_live_status_is_read_from_the_manifest_every_time()
    {
        var root = SteamWith("7", "1030", 20);
        var files = new GameScanners.SteamGameFiles(root);
        Assert.Equal(20, files.Read(SteamEntry("7"))!.Percent);

        SteamWith("7", "1030", 65); // Steam wrote more progress
        Assert.Equal(65, files.Read(SteamEntry("7"))!.Percent);

        SteamWith("7", "4", 100); // done
        Assert.Null(files.Read(SteamEntry("7")));
    }

    [Fact]
    public void Status_is_only_read_for_steam_games_with_a_numeric_id()
    {
        var files = new GameScanners.SteamGameFiles(SteamWith("7", "1030", 20));

        Assert.Null(files.Read(SteamEntry("7") with { Source = "epic" }));
        Assert.Null(files.Read(SteamEntry("../7")));
        Assert.Null(files.Read(SteamEntry("8")));
    }

    [Fact]
    public void Artwork_is_the_header_picture_steam_cached_and_nothing_else()
    {
        var root = SteamWith("7", "4", 0);
        var folder = Path.Combine(root, "appcache", "librarycache", "7", "abc123");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "library_header.jpg"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(folder, "library_hero.jpg"), [9, 9]);
        var files = new GameScanners.SteamGameFiles(root);

        Assert.True(files.Has(SteamEntry("7")));
        var art = files.Load(SteamEntry("7"))!;
        Assert.Equal([1, 2, 3], art.Bytes);
        Assert.Equal("image/jpeg", art.ContentType);
        Assert.False(files.Has(SteamEntry("8")));
        Assert.Null(files.Load(SteamEntry("..")));
    }

    [Fact]
    public void A_picture_over_the_size_limit_is_not_served()
    {
        var root = SteamWith("7", "4", 0);
        var folder = Path.Combine(root, "appcache", "librarycache", "7", "abc");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "library_header.jpg"), new byte[GameScanners.SteamGameFiles.MaxArtworkBytes + 1]);
        var files = new GameScanners.SteamGameFiles(root);

        Assert.False(files.Has(SteamEntry("7")));
        Assert.Null(files.Load(SteamEntry("7")));
    }

    private sealed class Throwing : IGameScanner
    {
        public string Source => "x";
        public GameScanResult Scan() => throw new UnauthorizedAccessException();
    }

    private sealed class SteamStub : IGameScanner
    {
        public string Source => "y";
        public GameScanResult Scan() => new("y", true, []);
    }
}
