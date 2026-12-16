using Lynk.PC.Core;

namespace Lynk.PC.Core.Tests;

public class GameImportTests
{
    private sealed class Store : IGameStore
    {
        public List<GameEntry> Saved { get; set; } = [];
        public int Saves { get; private set; }
        public Task<IReadOnlyList<GameEntry>> LoadAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<GameEntry>>(Saved.ToList());
        public Task SaveAsync(IReadOnlyList<GameEntry> games, CancellationToken ct = default) { Saved = games.ToList(); Saves++; return Task.CompletedTask; }
    }

    private readonly Store _store = new();
    private readonly GameCatalog _catalog;

    public GameImportTests() => _catalog = new GameCatalog(_store, _ => true);

    private static DiscoveredGame Steam(string id, string title) => new("steam", id, title, GameKind.Uri, "steam://rungameid/" + id);
    private static GameScanResult Steamed(params DiscoveredGame[] games) => new("steam", true, games);

    [Fact]
    public async Task New_games_are_added_visible()
    {
        Assert.True(await _catalog.ImportAsync([Steamed(Steam("1", "Hades"), Steam("2", "Doom"))]));

        Assert.Equal(["Doom", "Hades"], _catalog.VisibleGames.Select(g => g.Title).Order());
        Assert.All(_catalog.Games, g => { Assert.False(g.Hidden); Assert.Equal("steam", g.Source); });
    }

    [Fact]
    public async Task A_repeated_scan_changes_nothing_and_does_not_write()
    {
        await _catalog.ImportAsync([Steamed(Steam("1", "Hades"))]);
        var saves = _store.Saves;

        Assert.False(await _catalog.ImportAsync([Steamed(Steam("1", "Hades"))]));
        Assert.Equal(saves, _store.Saves);
    }

    [Fact]
    public async Task A_hidden_game_stays_hidden_and_keeps_its_id_across_scans()
    {
        await _catalog.ImportAsync([Steamed(Steam("1", "Hades"))]);
        var id = _catalog.Games[0].Id;
        await _catalog.SetHiddenAsync(id, true);

        await _catalog.ImportAsync([Steamed(Steam("1", "Hades II"))]);

        var game = Assert.Single(_catalog.Games);
        Assert.Equal(id, game.Id);
        Assert.True(game.Hidden);
        Assert.Equal("Hades II", game.Title);
        Assert.Empty(_catalog.VisibleGames);
    }

    [Fact]
    public async Task Hidden_games_are_invisible_to_the_tv_even_by_id()
    {
        await _catalog.ImportAsync([Steamed(Steam("1", "Hades"))]);
        var id = _catalog.Games[0].Id;
        Assert.NotNull(_catalog.Find(id));

        await _catalog.SetHiddenAsync(id, true);

        Assert.Null(_catalog.Find(id));
        await _catalog.SetHiddenAsync(id, false);
        Assert.NotNull(_catalog.Find(id));
    }

    [Fact]
    public async Task An_uninstalled_game_disappears_but_a_hidden_one_is_kept()
    {
        await _catalog.ImportAsync([Steamed(Steam("1", "Hades"), Steam("2", "Doom"))]);
        await _catalog.SetHiddenAsync(_catalog.Games.Single(g => g.Title == "Doom").Id, true);

        await _catalog.ImportAsync([Steamed()]);

        Assert.Equal(["Doom"], _catalog.Games.Select(g => g.Title));
    }

    [Fact]
    public async Task A_launcher_that_could_not_be_read_loses_nothing()
    {
        await _catalog.ImportAsync([Steamed(Steam("1", "Hades"))]);

        Assert.False(await _catalog.ImportAsync([new GameScanResult("steam", false, [])]));

        Assert.Single(_catalog.Games);
    }

    [Fact]
    public async Task Games_added_by_hand_are_never_removed_or_duplicated()
    {
        await _catalog.AddAsync("My Hades", GameKind.Uri, "steam://rungameid/1");

        await _catalog.ImportAsync([Steamed(Steam("1", "Hades"))]);
        await _catalog.ImportAsync([Steamed()]);

        var game = Assert.Single(_catalog.Games);
        Assert.Equal("My Hades", game.Title);
        Assert.Null(game.Source);
    }

    [Fact]
    public async Task Titles_stay_unique_because_the_tv_looks_games_up_by_title()
    {
        await _catalog.ImportAsync([
            Steamed(Steam("1", "Control")),
            new GameScanResult("epic", true, [new DiscoveredGame("epic", "ctl", "control", GameKind.Uri, "com.epicgames.launcher://apps/a%3Ab%3Ac?action=launch&silent=true")]),
        ]);

        Assert.Equal(2, _catalog.Games.Count);
        Assert.Equal(2, _catalog.Games.Select(g => g.Title.ToLowerInvariant()).Distinct().Count());
    }

    [Fact]
    public async Task Entries_that_fail_validation_are_skipped()
    {
        await _catalog.ImportAsync([
            new GameScanResult("gog", true, [
                new DiscoveredGame("gog", "1", "Fine", GameKind.Executable, @"C:\Games\fine.exe"),
                new DiscoveredGame("gog", "2", "Relative", GameKind.Executable, @"games\x.exe"),
                new DiscoveredGame("gog", "3", "Share", GameKind.Executable, @"\\server\share\x.exe"),
                new DiscoveredGame("gog", "4", "Wrong scheme", GameKind.Uri, "http://example.com"),
            ]),
        ]);

        Assert.Equal(["Fine"], _catalog.Games.Select(g => g.Title));
    }

    [Fact]
    public async Task Long_titles_are_shortened_instead_of_dropped()
    {
        await _catalog.ImportAsync([Steamed(Steam("1", new string('x', 100)))]);

        Assert.Equal(GameValidator.MaxTitleLength, Assert.Single(_catalog.Games).Title.Length);
    }

    [Fact]
    public async Task Old_game_files_without_the_new_fields_still_load_as_visible_manual_games()
    {
        var json = """[{"Id":"a","Title":"Old","Kind":1,"Target":"steam://rungameid/9","LastPlayedAt":null}]""";
        var entries = System.Text.Json.JsonSerializer.Deserialize<List<GameEntry>>(json, new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

        Assert.False(entries[0].Hidden);
        Assert.Null(entries[0].Source);
    }

    [Fact]
    public async Task Update_status_follows_the_scans_without_rewriting_the_list()
    {
        await _catalog.ImportAsync([Steamed(Steam("1", "Hades"))]);
        var id = _catalog.Games[0].Id;
        var saves = _store.Saves;
        var raised = 0;
        _catalog.StatusChanged += (_, _) => raised++;

        var updating = Steam("1", "Hades") with { Update = new GameUpdate(12) };
        Assert.False(await _catalog.ImportAsync([Steamed(updating)]));
        Assert.Equal(new GameUpdate(12), _catalog.UpdateOf(id));

        await _catalog.ImportAsync([Steamed(updating)]); // same status: no event
        await _catalog.ImportAsync([Steamed(updating with { Update = new GameUpdate(40) })]);
        await _catalog.ImportAsync([Steamed(Steam("1", "Hades"))]);

        Assert.Null(_catalog.UpdateOf(id));
        Assert.Equal(3, raised);
        Assert.Equal(saves, _store.Saves);
    }

    [Fact]
    public async Task A_launcher_that_could_not_be_read_keeps_the_last_known_update_status()
    {
        await _catalog.ImportAsync([Steamed(Steam("1", "Hades") with { Update = new GameUpdate(5) })]);
        var id = _catalog.Games[0].Id;

        await _catalog.ImportAsync([new GameScanResult("steam", false, [])]);

        Assert.Equal(new GameUpdate(5), _catalog.UpdateOf(id));
    }
}
