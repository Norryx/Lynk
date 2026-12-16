using System.Buffers.Binary;
using System.Text;
using Lynk.PC.Core;
using Microsoft.Extensions.Logging;

namespace Lynk.PC.Infrastructure;

/// <summary>
/// Whether a Steam game supports a controller, read from the app information the Steam client keeps on this PC
/// (<c>appcache\appinfo\appinfo_XX.vdf</c>). Nothing is asked over the network. The format is Valve's own and
/// undocumented, so anything unexpected means "unknown" rather than an error.
/// </summary>
/// <remarks>
/// One file: a 44 byte header (magic, version, shard, record table offset, record count, record table size, key
/// count, key bytes, data bytes, 8 more), 80 byte records (app id, offset into the data, size), the key names as
/// zero-terminated strings, then the data. Each entry is a 20 byte hash followed by binary key-value data whose names
/// are indexes into the keys.
/// </remarks>
public sealed class SteamControllerSupport(string? steamRoot = null, ILogger? logger = null) : IGameControllerSupport
{
    private const uint Magic = 0x0756442A;
    private const int HeaderSize = 44, RecordSize = 80, HashSize = 20, MaxDepth = 16, MaxFileBytes = 8 * 1024 * 1024;
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private Dictionary<uint, string> _support = [];
    private (int Count, long Newest) _stamp;
    private DateTime _checked;

    public string? Of(GameEntry game)
    {
        if (game.Source != "steam" || !uint.TryParse(game.ExternalId, out var id)) return null;
        lock (_gate)
        {
            if (DateTime.UtcNow - _checked >= CheckEvery) Refresh();
            return _support.GetValueOrDefault(id);
        }
    }

    private void Refresh()
    {
        _checked = DateTime.UtcNow;
        try
        {
            var root = steamRoot ?? GameScanners.SteamScanner.FindRoot();
            var folder = root is null ? null : new DirectoryInfo(Path.Combine(root, "appcache", "appinfo"));
            if (folder is not { Exists: true }) return;

            var files = folder.GetFiles("appinfo_*.vdf");
            var stamp = (files.Length, files.Length == 0 ? 0 : files.Max(f => f.LastWriteTimeUtc.Ticks));
            if (stamp == _stamp) return;

            var support = new Dictionary<uint, string>();
            foreach (var file in files)
            {
                try
                {
                    if (file.Length <= MaxFileBytes) Read(File.ReadAllBytes(file.FullName), support);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    logger?.LogDebug(ex, "Skipped an unreadable Steam app information file");
                }
            }
            _support = support;
            _stamp = stamp;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            logger?.LogWarning(ex, "Could not read controller support from Steam");
        }
    }

    /// <summary>Adds "full" or "partial" for every game in one file that says so.</summary>
    public static void Read(ReadOnlySpan<byte> file, IDictionary<uint, string> support)
    {
        if (file.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(file) != Magic) return;
        int U32(ReadOnlySpan<byte> data, int at) => (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(data[at..]), int.MaxValue);

        var count = U32(file, 16);
        var keyCount = U32(file, 24);
        var keyBytes = U32(file, 28);
        var dataBytes = U32(file, 32);
        var dataStart = (long)file.Length - dataBytes;
        var keyStart = dataStart - keyBytes;
        if (keyStart < HeaderSize + (long)count * RecordSize || keyCount > keyBytes) return;

        var keys = new string[keyCount];
        var rest = file.Slice((int)keyStart, keyBytes);
        for (var i = 0; i < keys.Length; i++)
        {
            var end = rest.IndexOf((byte)0);
            if (end < 0) return;
            keys[i] = Encoding.UTF8.GetString(rest[..end]);
            rest = rest[(end + 1)..];
        }

        var data = file[(int)dataStart..];
        for (var i = 0; i < count; i++)
        {
            var record = file[(HeaderSize + i * RecordSize)..];
            var id = BinaryPrimitives.ReadUInt32LittleEndian(record);
            var offset = U32(record, 4);
            var size = U32(record, 8);
            if (size < HashSize || (long)offset + size > data.Length) continue;

            var position = 0;
            if (ReadObject(data.Slice(offset + HashSize, size - HashSize), ref position, keys, 0) is { } entry && Of(entry) is { } value)
                support[id] = value;
        }
    }

    /// <summary>Steam's own field first, then the store categories: 28 is full and 18 partial controller support.</summary>
    private static string? Of(Dictionary<string, object> entry)
    {
        var app = Child(entry, "appinfo") ?? entry;
        if (Child(app, "common") is not { } common) return null;
        if (common.GetValueOrDefault("controller_support") is string stated && stated is "full" or "partial") return stated;
        var categories = Child(common, "category");
        if (categories?.ContainsKey("category_28") == true) return "full";
        return categories?.ContainsKey("category_18") == true ? "partial" : null;

        static Dictionary<string, object>? Child(Dictionary<string, object> parent, string name)
            => parent.GetValueOrDefault(name) as Dictionary<string, object>;
    }

    /// <summary>One block of binary key-value data, or null when it is cut short or holds something unknown.</summary>
    private static Dictionary<string, object>? ReadObject(ReadOnlySpan<byte> data, ref int at, string[] keys, int depth)
    {
        if (depth > MaxDepth) return null;
        var result = new Dictionary<string, object>();
        while (at < data.Length)
        {
            var type = data[at++];
            if (type == 8) return result;
            if (at + 4 > data.Length) return null;
            var key = BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);
            at += 4;
            if (key >= keys.Length) return null;

            object value;
            switch (type)
            {
                case 0:
                    if (ReadObject(data, ref at, keys, depth + 1) is not { } child) return null;
                    value = child;
                    break;
                case 1:
                    var length = data[at..].IndexOf((byte)0);
                    if (length < 0) return null;
                    value = Encoding.UTF8.GetString(data.Slice(at, length));
                    at += length + 1;
                    break;
                case 2 or 3 or 4 or 6:
                    at += 4;
                    value = 0;
                    break;
                case 7 or 10:
                    at += 8;
                    value = 0;
                    break;
                default:
                    return null;
            }
            result[keys[key]] = value;
        }
        // The outermost block of an entry has no end marker of its own.
        return depth == 0 && at == data.Length ? result : null;
    }
}
