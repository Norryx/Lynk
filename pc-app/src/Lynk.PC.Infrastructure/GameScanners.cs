using System.Text.Json;
using System.Text.RegularExpressions;
using Lynk.PC.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace Lynk.PC.Infrastructure;

/// <summary>
/// Reads the games the user's launchers already know about, from the launchers' own files. It only reads: nothing is
/// started, installed or changed, and a launcher that is missing or unreadable simply reports itself as unavailable.
/// </summary>
public static partial class GameScanners
{
    public static IReadOnlyList<IGameScanner> CreateDefault(ILogger? logger = null) =>
        [new SteamScanner(logger), new EpicScanner(logger), new GogScanner(logger)];

    public static IReadOnlyList<GameScanResult> ScanAll(IEnumerable<IGameScanner> scanners, ILogger? logger = null)
    {
        var results = new List<GameScanResult>();
        foreach (var scanner in scanners)
        {
            try { results.Add(scanner.Scan()); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or System.Security.SecurityException)
            {
                logger?.LogWarning(ex, "Scanning {Source} failed", scanner.Source);
                results.Add(new GameScanResult(scanner.Source, false, []));
            }
        }
        return results;
    }

    // ---- Steam ----

    [GeneratedRegex("^\\s*\"([^\"]+)\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"\\s*$")]
    private static partial Regex KeyValueLine();

    /// <summary>The flat <c>"key" "value"</c> pairs of a Valve text file, in order. Nested blocks are walked through, not parsed.</summary>
    public static IEnumerable<(string Key, string Value)> ParseKeyValues(string text)
    {
        foreach (var line in text.Split('\n'))
        {
            var m = KeyValueLine().Match(line.TrimEnd('\r'));
            if (m.Success) yield return (m.Groups[1].Value, m.Groups[2].Value.Replace("\\\\", "\\").Replace("\\\"", "\""));
        }
    }

    /// <summary>Library folders from <c>libraryfolders.vdf</c> (the <c>path</c> values).</summary>
    public static IReadOnlyList<string> ParseSteamLibraries(string vdf)
        => ParseKeyValues(vdf).Where(p => p.Key == "path" && p.Value.Length > 0).Select(p => p.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static readonly string[] SteamToolPrefixes = ["Steamworks Common", "Steam Linux Runtime", "Proton", "Steam Controller Configs"];

    /// <summary>One game from an <c>appmanifest_*.acf</c>, or null for tools, runtimes and games that are not fully installed.</summary>
    public static DiscoveredGame? ParseSteamManifest(string acf)
    {
        string? appId = null, name = null;
        long flags = 0, toDownload = 0, downloaded = 0, toStage = 0, staged = 0;
        foreach (var (key, value) in ParseKeyValues(acf))
        {
            if (key == "appid" && appId is null) appId = value;
            else if (key == "name" && name is null) name = value;
            else if (key == "StateFlags" && flags == 0) long.TryParse(value, out flags);
            else if (key == "BytesToDownload") long.TryParse(value, out toDownload);
            else if (key == "BytesDownloaded") long.TryParse(value, out downloaded);
            else if (key == "BytesToStage") long.TryParse(value, out toStage);
            else if (key == "BytesStaged") long.TryParse(value, out staged);
        }

        if (appId is null || name is null || !appId.All(char.IsAsciiDigit) || appId.Length is 0 or > 12) return null;
        if ((flags & 4) == 0) return null; // 4 = fully installed; anything else is downloading, updating or half removed
        // 228980: Steamworks redistributables, 431960: Wallpaper Engine (software, not a game).
        if (appId is "228980" or "431960" || SteamToolPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))) return null;

        // Update bits (EAppState): 2 update required, 256 running, 512 paused, 1024 started, 1048576 downloading,
        // 2097152 staging, 4194304 committing. "Required" alone is a pending update: Steam starts it when the game is started.
        var paused = (flags & 512) != 0;
        GameUpdate? update = (flags & 2) != 0 ? new GameUpdate(null, Pending: true) : null;
        if (paused || (flags & (256 | 1024 | 1048576 | 2097152 | 4194304)) != 0)
        {
            // Download and staging together, so the percentage only ever goes up.
            var total = toDownload + toStage;
            int? percent = total > 0 ? (int)Math.Clamp((downloaded + staged) * 100 / total, 0, 99) : null;
            update = new GameUpdate(percent, paused);
        }
        return new DiscoveredGame("steam", appId, name, GameKind.Uri, "steam://rungameid/" + appId, update);
    }

    public sealed class SteamScanner(ILogger? logger = null, string? steamRoot = null) : IGameScanner
    {
        public string Source => "steam";

        public GameScanResult Scan()
        {
            var root = steamRoot ?? FindRoot();
            if (root is null || !Directory.Exists(Path.Combine(root, "steamapps"))) return new GameScanResult(Source, false, []);

            var games = new List<DiscoveredGame>();
            foreach (var library in Libraries(root))
            {
                var apps = Path.Combine(library, "steamapps");
                if (!Directory.Exists(apps)) continue; // for example a library on a drive that is not plugged in
                foreach (var file in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
                {
                    try
                    {
                        if (ParseSteamManifest(File.ReadAllText(file)) is { } game) games.Add(game);
                    }
                    catch (IOException ex) { logger?.LogDebug(ex, "Skipped an unreadable Steam manifest"); }
                }
            }
            return new GameScanResult(Source, true, games);
        }

        internal static string? FindRoot()
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is string path && path.Length > 0) return Path.GetFullPath(path);
            var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
            return Directory.Exists(fallback) ? fallback : null;
        }

        internal static IReadOnlyList<string> Libraries(string root)
        {
            var libraries = new List<string> { root };
            var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf)) libraries.AddRange(ParseSteamLibraries(File.ReadAllText(vdf)));
            return libraries.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    /// <summary>
    /// Steam's own files for one game: the live state of its manifest and the preview picture its client cached. The folder
    /// and file names are built from the numeric app id only, so nothing a caller sends can point elsewhere.
    /// </summary>
    public sealed class SteamGameFiles(string? steamRoot = null) : IGameStatusReader, IGameArtwork
    {
        public const int MaxArtworkBytes = 1_500_000;

        private static string? AppId(GameEntry game)
            => game.Source == "steam" && game.ExternalId is { Length: > 0 and <= 12 } id && id.All(char.IsAsciiDigit) ? id : null;

        private string? Root => steamRoot ?? SteamScanner.FindRoot();

        public GameUpdate? Read(GameEntry game)
        {
            if (AppId(game) is not { } id || Root is not { } root) return null;
            foreach (var library in SteamScanner.Libraries(root))
            {
                var manifest = Path.Combine(library, "steamapps", $"appmanifest_{id}.acf");
                if (!File.Exists(manifest)) continue;
                try { return ParseSteamManifest(File.ReadAllText(manifest))?.Update; }
                catch (IOException) { return null; }
            }
            return null;
        }

        /// <summary>
        /// The folder a Steam game is installed in, from its manifest. It must be a real sub-folder of that library's <c>common</c>
        /// folder: a manifest value that is empty, rooted or climbs out of it is refused, so this can never point at a shared folder.
        /// </summary>
        public string? InstallDirectory(GameEntry game)
        {
            if (AppId(game) is not { } id || Root is not { } root) return null;
            foreach (var library in SteamScanner.Libraries(root))
            {
                var manifest = Path.Combine(library, "steamapps", $"appmanifest_{id}.acf");
                if (!File.Exists(manifest)) continue;
                try
                {
                    var name = ParseKeyValues(File.ReadAllText(manifest)).FirstOrDefault(p => p.Key == "installdir").Value;
                    if (string.IsNullOrWhiteSpace(name) || Path.IsPathRooted(name) || name.Any(char.IsControl)) return null;
                    var common = Path.GetFullPath(Path.Combine(library, "steamapps", "common")).TrimEnd('\\') + "\\";
                    var dir = Path.GetFullPath(Path.Combine(common, name)).TrimEnd('\\');
                    return dir.StartsWith(common, StringComparison.OrdinalIgnoreCase) && dir.Length > common.Length ? dir : null;
                }
                catch (IOException) { return null; }
            }
            return null;
        }

        private string? ArtworkPath(GameEntry game)
        {
            if (AppId(game) is not { } id || Root is not { } root) return null;
            var cache = Path.Combine(root, "appcache", "librarycache");
            var folder = Path.Combine(cache, id);
            try
            {
                // Current Steam keeps it in a hash-named subfolder; older clients keep a flat file next to the folders.
                if (Directory.Exists(folder))
                {
                    foreach (var name in new[] { "library_header.jpg", "header.jpg" })
                    {
                        var hit = Directory.EnumerateFiles(folder, name, SearchOption.AllDirectories).FirstOrDefault();
                        if (hit is not null) return hit;
                    }
                }
                var legacy = Path.Combine(cache, id + "_header.jpg");
                return File.Exists(legacy) ? legacy : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }

        public bool Has(GameEntry game) => ArtworkPath(game) is { } path && new FileInfo(path).Length is > 0 and <= MaxArtworkBytes;

        public GameArtworkFile? Load(GameEntry game)
        {
            if (ArtworkPath(game) is not { } path) return null;
            try
            {
                var info = new FileInfo(path);
                if (info.Length is 0 or > MaxArtworkBytes) return null;
                return new GameArtworkFile(File.ReadAllBytes(path), "image/jpeg");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    // ---- Epic Games ----

    /// <summary>One game from an Epic <c>.item</c> manifest, or null for add-ons, other apps and unfinished installs.</summary>
    public static DiscoveredGame? ParseEpicManifest(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string? Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        var title = Str("DisplayName");
        var app = Str("AppName");
        var ns = Str("CatalogNamespace");
        var item = Str("CatalogItemId");
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrEmpty(app) || string.IsNullOrEmpty(ns) || string.IsNullOrEmpty(item)) return null;
        if (root.TryGetProperty("bIsIncompleteInstall", out var incomplete) && incomplete.ValueKind == JsonValueKind.True) return null;

        var main = Str("MainGameAppName");
        if (!string.IsNullOrEmpty(main) && main != app) return null; // add-on of another game
        if (!root.TryGetProperty("AppCategories", out var categories) || categories.ValueKind != JsonValueKind.Array
            || !categories.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.String && c.GetString() == "games")) return null;

        var link = $"com.epicgames.launcher://apps/{Uri.EscapeDataString(ns)}%3A{Uri.EscapeDataString(item)}%3A{Uri.EscapeDataString(app)}?action=launch&silent=true";
        return new DiscoveredGame("epic", app, title, GameKind.Uri, link);
    }

    public sealed class EpicScanner(ILogger? logger = null, string? manifestDirectory = null) : IGameScanner
    {
        public string Source => "epic";

        public GameScanResult Scan()
        {
            var dir = manifestDirectory ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
            if (!Directory.Exists(dir)) return new GameScanResult(Source, false, []);

            var games = new List<DiscoveredGame>();
            foreach (var file in Directory.EnumerateFiles(dir, "*.item"))
            {
                try
                {
                    if (ParseEpicManifest(File.ReadAllText(file)) is { } game) games.Add(game);
                }
                catch (Exception ex) when (ex is IOException or JsonException) { logger?.LogDebug(ex, "Skipped an unreadable Epic manifest"); }
            }
            return new GameScanResult(Source, true, games);
        }
    }

    // ---- GOG ----

    public static DiscoveredGame? ParseGogEntry(string? id, string? name, string? exe)
        => string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(exe)
            ? null
            : new DiscoveredGame("gog", id, name, GameKind.Executable, exe);

    public sealed class GogScanner(ILogger? logger = null) : IGameScanner
    {
        public string Source => "gog";

        public GameScanResult Scan()
        {
            using var games = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games");
            if (games is null) return new GameScanResult(Source, false, []);

            var found = new List<DiscoveredGame>();
            foreach (var id in games.GetSubKeyNames())
            {
                using var key = games.OpenSubKey(id);
                if (ParseGogEntry(id, key?.GetValue("gameName") as string, key?.GetValue("exe") as string) is { } game) found.Add(game);
                else logger?.LogDebug("Skipped an incomplete GOG entry");
            }
            return new GameScanResult(Source, true, found);
        }
    }
}
