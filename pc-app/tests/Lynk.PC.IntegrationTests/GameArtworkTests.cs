using System.Buffers.Binary;
using System.Text.Json;
using Lynk.PC.Core;
using Lynk.PC.Infrastructure;

namespace Lynk.PC.IntegrationTests;

public sealed class GameArtworkTests : IDisposable
{
    // A 3 x 4 pixel picture; the reader goes by content, not by the name's ending.
    private static readonly byte[] Upright = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAMAAAAECAIAAADETxJQAAAAE0lEQVR4nGM8oaHBAAZMEAoHCwAq+AEg1RIgXwAAAABJRU5ErkJggg==");

    private const string Hash = "fbae89fad70c05cd1979316f620e64a9";
    private static readonly string Notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
    private readonly string _dir = Directory.CreateTempSubdirectory("lynk-art").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private GameArtwork Artwork(string? hash = Hash, string executable = "game.exe")
    {
        File.WriteAllText(Path.Combine(_dir, "installations.jsonl"), JsonSerializer.Serialize(new
        {
            installationId = "A1", complete = true, dir = _dir, @namespace = "ns", itemId = "item", artifactId = "Potoo", launchExecutable = executable,
        }));
        Directory.CreateDirectory(Path.Combine(_dir, "images"));
        Directory.CreateDirectory(Path.Combine(_dir, "cache", "prod"));
        File.WriteAllText(Path.Combine(_dir, "cache", "prod", "catalog-cache.json"), JsonSerializer.Serialize(new
        {
            items = new { item = new { item = new { keyImages = new[] { new { type = "DieselGameBoxTall", md5 = hash } } } } },
        }));
        return new GameArtwork(new GameScanners.SteamGameFiles(_dir), new GameScanners.EpicScanner(dataDirectory: _dir));
    }

    private static readonly GameEntry Epic = new("1", "Overcooked! 2", GameKind.Uri, "com.epicgames.launcher://apps/x", null, "epic", "Potoo");

    private static void IsTile(GameArtworkFile? art)
    {
        Assert.NotNull(art);
        Assert.Equal("image/jpeg", art.ContentType);
        // The size from the JPEG's frame header.
        var at = art.Bytes.AsSpan().IndexOf(new byte[] { 0xFF, 0xC0 });
        Assert.Equal(GameArtwork.Height, BinaryPrimitives.ReadUInt16BigEndian(art.Bytes.AsSpan(at + 5)));
        Assert.Equal(GameArtwork.Width, BinaryPrimitives.ReadUInt16BigEndian(art.Bytes.AsSpan(at + 7)));
    }

    [Fact]
    public void An_epic_game_shows_the_box_art_its_launcher_keeps()
    {
        var artwork = Artwork();
        File.WriteAllBytes(Path.Combine(_dir, "images", Hash + ".jpg"), Upright);

        Assert.True(artwork.Has(Epic));
        IsTile(artwork.Load(Epic));
        Assert.False(artwork.Has(Epic with { ExternalId = "Other" }));
    }

    [Fact]
    public void An_epic_game_without_box_art_shows_the_icon_of_its_program()
    {
        File.Copy(Notepad, Path.Combine(_dir, "game.exe"));
        IsTile(Artwork().Load(Epic));
    }

    [Fact]
    public void Names_in_epics_files_cannot_lead_out_of_its_folders()
    {
        File.WriteAllBytes(Path.Combine(_dir, "secret.jpg"), Upright);
        Assert.False(Artwork("../secret").Has(Epic));
        Assert.False(Artwork(executable: Notepad).Has(Epic));
    }

    [Theory]
    [InlineData("rockstar")]
    [InlineData(null)]
    public void A_game_started_by_its_program_shows_its_icon(string? source)
        => IsTile(Artwork().Load(new GameEntry("2", "Game", GameKind.Executable, Notepad, null, source, "id")));

    [Fact]
    public void A_damaged_picture_or_a_program_without_an_icon_shows_nothing()
    {
        var artwork = Artwork();
        File.WriteAllText(Path.Combine(_dir, "images", Hash + ".jpg"), "not a picture");
        File.WriteAllText(Path.Combine(_dir, "plain.exe"), "not a program");

        Assert.False(artwork.Has(Epic));
        Assert.Null(artwork.Load(new GameEntry("2", "Game", GameKind.Executable, Path.Combine(_dir, "plain.exe"))));
        Assert.Null(artwork.Load(new GameEntry("3", "Game", GameKind.Executable, Path.Combine(_dir, "gone.exe"))));
    }
}
