using System.Text;
using Lynk.PC.Core;
using Lynk.PC.Infrastructure;

namespace Lynk.PC.IntegrationTests;

public sealed class SteamControllerSupportTests
{
    private static readonly string[] Keys = ["appinfo", "common", "name", "controller_support", "category", "category_18", "category_28"];

    private static void Field(MemoryStream s, byte type, string key)
    {
        s.WriteByte(type);
        s.Write(BitConverter.GetBytes(Array.IndexOf(Keys, key)));
    }

    private static byte[] Entry(string? stated = null, string? category = null)
    {
        var s = new MemoryStream();
        s.Write(new byte[20]); // the hash in front of every entry
        Field(s, 0, "appinfo");
        Field(s, 0, "common");
        Field(s, 1, "name");
        s.Write("Game\0"u8);
        if (stated is not null)
        {
            Field(s, 1, "controller_support");
            s.Write(Encoding.UTF8.GetBytes(stated + "\0"));
        }
        if (category is not null)
        {
            Field(s, 0, "category");
            Field(s, 2, category);
            s.Write(BitConverter.GetBytes(1));
            s.WriteByte(8);
        }
        s.WriteByte(8);
        s.WriteByte(8);
        return s.ToArray();
    }

    private static byte[] File(uint magic, params (uint Id, byte[] Data)[] entries)
    {
        var keys = Encoding.UTF8.GetBytes(string.Concat(Keys.Select(k => k + "\0")));
        var s = new MemoryStream();
        foreach (var value in new[]
        {
            (int)magic, 1, 0, 256, entries.Length, entries.Length * 80,
            Keys.Length, keys.Length, entries.Sum(e => e.Data.Length), 0, 0,
        })
            s.Write(BitConverter.GetBytes(value));

        var offset = 0;
        foreach (var (id, data) in entries)
        {
            var record = new byte[80];
            BitConverter.GetBytes(id).CopyTo(record, 0);
            BitConverter.GetBytes(offset).CopyTo(record, 4);
            BitConverter.GetBytes(data.Length).CopyTo(record, 8);
            s.Write(record);
            offset += data.Length;
        }
        s.Write(keys);
        foreach (var (_, data) in entries) s.Write(data);
        return s.ToArray();
    }

    private const uint Good = 0x0756442A;

    private static Dictionary<uint, string> Read(byte[] file)
    {
        var found = new Dictionary<uint, string>();
        SteamControllerSupport.Read(file, found);
        return found;
    }

    [Fact]
    public void Reads_the_stated_support_and_falls_back_to_the_categories()
    {
        var found = Read(File(Good,
            (1, Entry(stated: "full")), (2, Entry(stated: "partial")),
            (3, Entry(category: "category_28")), (4, Entry(category: "category_18")), (5, Entry())));

        Assert.Equal(new Dictionary<uint, string> { [1] = "full", [2] = "partial", [3] = "full", [4] = "partial" }, found);
    }

    [Fact]
    public void An_unknown_format_or_a_cut_file_says_nothing_and_does_not_throw()
    {
        var file = File(Good, (1, Entry(stated: "full")));

        Assert.Empty(Read(File(0x07564429, (1, Entry(stated: "full")))));
        for (var length = 0; length < file.Length; length++) Assert.Empty(Read(file[..length]));
    }

    [Fact]
    public void A_damaged_entry_is_skipped_and_deep_nesting_is_refused()
    {
        var deep = new MemoryStream();
        deep.Write(new byte[20]);
        for (var i = 0; i < 10_000; i++) Field(deep, 0, "common");

        var found = Read(File(Good, (1, deep.ToArray()), (2, [.. new byte[20], 0, 255, 255, 255, 255]), (4, [1, 2]), (3, Entry(stated: "full"))));

        Assert.Equal([3u], found.Keys);
    }

    [Fact]
    public void Only_Steam_games_are_looked_up_in_the_folder_Steam_keeps()
    {
        var root = Directory.CreateTempSubdirectory("lynk-steam-").FullName;
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, "appcache", "appinfo")).FullName;
            System.IO.File.WriteAllBytes(Path.Combine(folder, "appinfo_00.vdf"), File(Good, (252950, Entry(stated: "partial"))));
            var support = new SteamControllerSupport(root);
            GameEntry Game(string? source, string? id) => new("g", "Game", GameKind.Uri, "steam://x", Source: source, ExternalId: id);

            Assert.Equal("partial", support.Of(Game("steam", "252950")));
            Assert.Null(support.Of(Game("epic", "252950")));
            Assert.Null(support.Of(Game(null, null)));
            Assert.Null(support.Of(Game("steam", "1")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
