using System.Text.Json;
using Lynk.PC.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace Lynk.PC.Infrastructure;

public static partial class GameScanners
{
    /// <summary>The latest record of one installation in the newer Epic launcher's <c>installations.jsonl</c>.</summary>
    public sealed record EpicInstallation(
        string Id, string Directory, string Namespace, string ItemId, string ArtifactId, bool Complete, bool Updating, string Executable);

    /// <summary>
    /// The launcher appends a record on every change, so the last one of an installation counts. A line that cannot be read
    /// (the header, or one still being written) is skipped.
    /// </summary>
    public static IReadOnlyList<EpicInstallation> ParseEpicInstallations(string jsonl)
    {
        var latest = new Dictionary<string, EpicInstallation>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in jsonl.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                string Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
                var id = Str("installationId");
                if (id.Length == 0 || !id.All(char.IsAsciiLetterOrDigit)) continue;
                var complete = root.TryGetProperty("complete", out var c) && c.ValueKind == JsonValueKind.True;
                latest[id] = new EpicInstallation(id, Str("dir"), Str("namespace"), Str("itemId"), Str("artifactId"), complete,
                    Str("pendingVersion").Length > 0, Str("launchExecutable"));
            }
            catch (JsonException) { }
        }
        return [.. latest.Values];
    }

    private static string EpicLink(string ns, string item, string app)
        => $"com.epicgames.launcher://apps/{Uri.EscapeDataString(ns)}%3A{Uri.EscapeDataString(item)}%3A{Uri.EscapeDataString(app)}?action=launch&silent=true";

    private static string? EpicUninstallTitle(string artifactId)
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\EpicGames-" + artifactId);
        return key?.GetValue("DisplayName") as string;
    }

    /// <summary>
    /// Reads the newer Epic launcher's per-user data when it exists and the older launcher's manifest folder otherwise, so
    /// manifests left behind by the old launcher are not believed once the new one is in use.
    /// </summary>
    public sealed class EpicScanner(
        ILogger? logger = null, string? manifestDirectory = null, string? dataDirectory = null,
        Func<string, string?>? uninstallTitle = null) : IGameScanner
    {
        public string Source => "epic";

        // A caller that names only the old folder (the tests) must not pick up this PC's real launcher data.
        private string DataDirectory => dataDirectory
            ?? (manifestDirectory is null
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "com.epicgames.eglv2")
                : "");

        private string Records => DataDirectory.Length == 0 ? "" : Path.Combine(DataDirectory, "installations.jsonl");

        public GameScanResult Scan() => File.Exists(Records) ? ScanInstallations() : ScanManifests();

        /// <summary>Where a game is installed, for closing it. Null if this launcher's records do not say.</summary>
        public string? InstallDirectory(string artifactId)
            => File.Exists(Records)
                ? ParseEpicInstallations(ReadShared(Records)).FirstOrDefault(i => i.ArtifactId == artifactId)?.Directory
                : null;

        /// <summary>The box art the newer launcher keeps for a game: its catalog names pictures by a hash that is also the file name.</summary>
        public string? Picture(string artifactId)
        {
            try
            {
                if (!File.Exists(Records)
                    || ParseEpicInstallations(ReadShared(Records)).FirstOrDefault(i => i.ArtifactId == artifactId) is not { } installed) return null;
                using var catalog = JsonDocument.Parse(ReadShared(Path.Combine(DataDirectory, "cache", "prod", "catalog-cache.json")));
                if (!catalog.RootElement.TryGetProperty("items", out var items) || !items.TryGetProperty(installed.ItemId, out var entry)
                    || !entry.TryGetProperty("item", out var item) || !item.TryGetProperty("keyImages", out var images)) return null;
                // The wide one first, it fits the tile best; the launcher usually keeps just the upright one.
                foreach (var type in new[] { "DieselGameBox", "DieselGameBoxTall" })
                {
                    foreach (var image in images.EnumerateArray().Where(i => i.GetProperty("type").GetString() == type))
                    {
                        if (image.GetProperty("md5").GetString() is not { Length: 32 } hash || !hash.All(char.IsAsciiHexDigit)) continue;
                        var file = Path.Combine(DataDirectory, "images", hash + ".jpg");
                        if (File.Exists(file)) return file;
                    }
                }
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException)
            {
                logger?.LogDebug(ex, "Epic's pictures could not be read");
                return null;
            }
        }

        /// <summary>The game's own program, from whichever launcher's records there are.</summary>
        public string? Program(string artifactId)
        {
            try
            {
                if (File.Exists(Records))
                {
                    return ParseEpicInstallations(ReadShared(Records)).FirstOrDefault(i => i.ArtifactId == artifactId) is { } i
                        ? Inside(i.Directory, i.Executable) : null;
                }
                if (!System.IO.Directory.Exists(Manifests)) return null;
                foreach (var file in System.IO.Directory.EnumerateFiles(Manifests, "*.item"))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(ReadShared(file));
                        string Str(string name) => doc.RootElement.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";
                        if (Str("AppName") == artifactId) return Inside(Str("InstallLocation"), Str("LaunchExecutable"));
                    }
                    catch (Exception ex) when (ex is JsonException or InvalidOperationException) { logger?.LogDebug(ex, "Skipped an unreadable Epic manifest"); }
                }
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }

        /// <summary>The program's path, or null when the record is empty or leads out of the game's folder.</summary>
        private static string? Inside(string folder, string program)
        {
            if (folder.Length == 0 || program.Length == 0 || !Path.IsPathFullyQualified(folder)) return null;
            var root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
            var path = Path.GetFullPath(Path.Combine(root, program));
            return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? path : null;
        }

        private string Manifests => manifestDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");

        // The launcher may be writing while Lynk reads.
        private static string ReadShared(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        private GameScanResult ScanInstallations()
        {
            var games = new List<DiscoveredGame>();
            foreach (var i in ParseEpicInstallations(ReadShared(Records)))
            {
                // Incomplete with a pending version is an update of an installed game; keep it listed. Without one it
                // is a first download, which cannot be played yet.
                if (!i.Complete && !i.Updating) continue;
                if (i.Namespace.Length == 0 || i.ItemId.Length == 0 || i.ArtifactId.Length == 0 || i.Executable.Length == 0) continue;
                if (!i.ArtifactId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')) continue;
                if (!System.IO.Directory.Exists(i.Directory)) continue;
                if (Title(i) is not { } title) continue;
                games.Add(new DiscoveredGame("epic", i.ArtifactId, title, GameKind.Uri, EpicLink(i.Namespace, i.ItemId, i.ArtifactId),
                    i.Complete ? null : new GameUpdate(null)));
            }
            return new GameScanResult(Source, true, games);
        }

        /// <summary>
        /// The name from the launcher's manifest copy, which also says whether this is a game at all. Without one, the name
        /// Windows lists it under for uninstalling.
        /// </summary>
        private string? Title(EpicInstallation i)
        {
            var item = Path.Combine(DataDirectory, "import-scan", "v1-items", i.Id + ".item");
            if (File.Exists(item))
            {
                try { return ParseEpicManifestTitle(ReadShared(item)); }
                catch (Exception ex) when (ex is IOException or JsonException) { logger?.LogDebug(ex, "Unreadable Epic manifest copy"); }
            }
            return (uninstallTitle ?? EpicUninstallTitle)(i.ArtifactId) is { Length: > 0 } name ? name : null;
        }

        private GameScanResult ScanManifests()
        {
            var dir = Manifests;
            if (!System.IO.Directory.Exists(dir)) return new GameScanResult(Source, false, []);

            var games = new List<DiscoveredGame>();
            foreach (var file in System.IO.Directory.EnumerateFiles(dir, "*.item"))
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

    /// <summary>The name in a manifest copy, or null if it describes an add-on or something that is not a game.</summary>
    private static string? ParseEpicManifestTitle(string json) => ParseEpicManifest(json)?.Title;
}
