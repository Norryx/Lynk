using System.Security.Cryptography;

namespace Lynk.PC.Core;

public enum GameKind
{
    /// <summary>A program on this PC, started directly.</summary>
    Executable,

    /// <summary>A launcher link such as steam://rungameid/..., handed to the Windows shell.</summary>
    Uri,

    /// <summary>The PC's screen itself. Nothing is started and the target is empty.</summary>
    Desktop,
}

/// <summary>
/// One launchable game. <see cref="Target"/> (a path or a link) exists only on the PC and is never
/// sent to a TV; the TV refers to a game by <see cref="Id"/> alone.
/// </summary>
/// <remarks>
/// <see cref="Source"/> is null for a game the user added by hand, a launcher name ("steam", "epic", "gog", "rockstar") for one Lynk
/// found and <see cref="BuiltInSource"/> for what Lynk itself offers; <see cref="ExternalId"/> is that launcher's own id for it. A <see cref="Hidden"/> game stays in the list but is
/// invisible to the TV and absent from the streaming host.
/// </remarks>
public sealed record GameEntry(
    string Id, string Title, GameKind Kind, string Target, DateTimeOffset? LastPlayedAt = null,
    string? Source = null, string? ExternalId = null, bool Hidden = false)
{
    public const string BuiltInSource = "lynk";
    public const string BigPictureId = "bigpicture";
    public const string DesktopId = "desktop";

    public bool IsBigPicture => Source == BuiltInSource && ExternalId == BigPictureId;
}

/// <summary>A game found in a launcher's own files. Nothing here is trusted until <see cref="GameValidator"/> accepts it.</summary>
public sealed record DiscoveredGame(string Source, string ExternalId, string Title, GameKind Kind, string Target, GameUpdate? Update = null);

/// <summary>
/// A game whose files are not up to date. While the launcher is downloading, <see cref="Percent"/> is the progress (null when it
/// gives no sizes) and <see cref="Paused"/> says whether the download is paused. <see cref="Pending"/> means an update exists but
/// has not started; the launcher starts it when the game is started.
/// </summary>
public sealed record GameUpdate(int? Percent, bool Paused = false, bool Pending = false);

/// <summary>Reads the current update state of one game straight from its launcher's files, never from a cache.</summary>
public interface IGameStatusReader
{
    GameUpdate? Read(GameEntry game);
}

public enum GameStopResult
{
    /** The game's processes were closed. */
    Stopped,

    /** None of the game's processes was running. */
    NotRunning,

    /** Lynk cannot tell which processes belong to this game (for example a launcher it does not know). */
    Unsupported,

    Failed,
}

/// <summary>Closes a game that a launcher started. The streaming host does not own such a game (it only handed a link to the launcher), so it cannot.</summary>
public interface IGameStopper
{
    Task<GameStopResult> StopAsync(GameEntry game, CancellationToken cancellationToken = default);

    /// <summary>Whether the game's programs are running now. Null when Lynk cannot tell which programs are the game's.</summary>
    bool? IsRunning(GameEntry game);

    /// <summary>The game's programs run but none has a window: it is on its way out (some take long), or still starting.</summary>
    bool IsClosing(GameEntry game);
}

public sealed record GameArtworkFile(byte[] Bytes, string ContentType);

/// <summary>Preview pictures, made from what the launcher or the game itself has on this PC. The PC chooses the file, never a caller.</summary>
public interface IGameArtwork
{
    bool Has(GameEntry game);
    GameArtworkFile? Load(GameEntry game);
}

/// <summary>Controller support of a game: "full", "partial", or null when its launcher says nothing Lynk can read.</summary>
public interface IGameControllerSupport
{
    string? Of(GameEntry game);
}

/// <summary>What one launcher scan found. <see cref="Available"/> is false when the launcher is absent or unreadable.</summary>
public sealed record GameScanResult(string Source, bool Available, IReadOnlyList<DiscoveredGame> Games);

public interface IGameScanner
{
    string Source { get; }
    GameScanResult Scan();
}

public enum GameValidationError
{
    None,
    InvalidTitle,
    PathNotAbsolute,
    NotAnExecutable,
    FileNotFound,
    InvalidUri,
    SchemeNotAllowed,
    Duplicate,
}

/// <summary>
/// Validation applied when an entry is added on the PC and again just before launching. The game
/// launch endpoint is effectively "run a program", so nothing outside this allow-list can be started.
/// </summary>
public static class GameValidator
{
    public const int MaxTitleLength = 64;

    /// <summary>Launcher schemes users can add. Anything else (file:, http:, ms-*:, javascript: ...) is refused.</summary>
    public static readonly IReadOnlySet<string> AllowedSchemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "steam", "com.epicgames.launcher", "goggalaxy", "uplay", "origin2", "battlenet", "eaapp",
    };

    public static readonly IReadOnlySet<string> AllowedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".lnk",
    };

    public static GameValidationError Validate(string? title, GameKind kind, string? target, Func<string, bool>? fileExists = null)
    {
        var cleanTitle = title?.Trim();
        if (string.IsNullOrEmpty(cleanTitle) || cleanTitle.Length > MaxTitleLength || cleanTitle.Any(char.IsControl))
        {
            return GameValidationError.InvalidTitle;
        }

        return kind switch
        {
            GameKind.Executable => ValidatePath(target, fileExists ?? File.Exists),
            GameKind.Uri => ValidateUri(target),
            GameKind.Desktop => target == "" ? GameValidationError.None : GameValidationError.InvalidUri,
            _ => GameValidationError.InvalidUri,
        };
    }

    private static GameValidationError ValidatePath(string? path, Func<string, bool> fileExists)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Any(char.IsControl) || path.StartsWith(@"\\", StringComparison.Ordinal)
            || !Path.IsPathFullyQualified(path))
        {
            // UNC paths are refused too: starting a program from a network share runs remote code.
            return GameValidationError.PathNotAbsolute;
        }

        if (!AllowedExtensions.Contains(Path.GetExtension(path)))
        {
            return GameValidationError.NotAnExecutable;
        }

        return fileExists(path) ? GameValidationError.None : GameValidationError.FileNotFound;
    }

    private static GameValidationError ValidateUri(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 512 || text.Any(char.IsControl)
            || !System.Uri.TryCreate(text, UriKind.Absolute, out var uri))
        {
            return GameValidationError.InvalidUri;
        }

        return AllowedSchemes.Contains(uri.Scheme) ? GameValidationError.None : GameValidationError.SchemeNotAllowed;
    }

    public static string NewId() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
}

public interface IGameStore
{
    Task<IReadOnlyList<GameEntry>> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(IReadOnlyList<GameEntry> games, CancellationToken cancellationToken = default);
}

/// <summary>The PC's list of games. Mutations are serialized and persisted before they are visible.</summary>
public sealed class GameCatalog
{
    private readonly IGameStore _store;
    private readonly Func<string, bool> _fileExists;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyList<GameEntry> _games = [];
    private IReadOnlyDictionary<string, GameUpdate> _updates = new Dictionary<string, GameUpdate>();

    public GameCatalog(IGameStore store, Func<string, bool>? fileExists = null)
    {
        _store = store;
        _fileExists = fileExists ?? File.Exists;
    }

    public event EventHandler? Changed;

    /// <summary>Raised when only the update status of games changed. It is not stored, so the list itself is not rewritten.</summary>
    public event EventHandler? StatusChanged;

    /// <summary>The update the launcher is running for this game, or null. Known only from the last scan.</summary>
    public GameUpdate? UpdateOf(string id) => _updates.TryGetValue(id, out var u) ? u : null;

    /// <summary>Every entry, hidden ones included (the PC window shows all of them).</summary>
    public IReadOnlyList<GameEntry> Games => _games;

    /// <summary>What the TV and the streaming host may see.</summary>
    public IReadOnlyList<GameEntry> VisibleGames => _games.Where(g => !g.Hidden).ToList();

    /// <summary>A visible entry by id. A hidden game is treated as absent so the TV cannot start it by guessing its id.</summary>
    public GameEntry? Find(string? id) => id is null ? null : _games.FirstOrDefault(g => g.Id == id && !g.Hidden);

    /// <summary>True when the entry can be started right now (a program must still exist; links and the desktop are assumed fine).</summary>
    public bool IsLaunchable(GameEntry game) =>
        game.Kind != GameKind.Executable || _fileExists(game.Target);

    /// <summary>Re-checks an entry with the same rules used when it was added (the file may have vanished since).</summary>
    public bool Revalidate(GameEntry game) =>
        GameValidator.Validate(game.Title, game.Kind, game.Target, _fileExists) == GameValidationError.None;

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _games = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task<(GameEntry? Game, GameValidationError Error)> AddAsync(
        string? title, GameKind kind, string? target, CancellationToken cancellationToken = default)
    {
        var error = GameValidator.Validate(title, kind, target, _fileExists);
        if (error != GameValidationError.None)
        {
            return (null, error);
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var cleanTarget = target!.Trim();
            if (_games.Any(g => g.Kind == kind && string.Equals(g.Target, cleanTarget, StringComparison.OrdinalIgnoreCase)))
            {
                return (null, GameValidationError.Duplicate);
            }

            var entry = new GameEntry(GameValidator.NewId(), title!.Trim(), kind, cleanTarget);
            var next = _games.Append(entry).ToList();
            await _store.SaveAsync(next, cancellationToken).ConfigureAwait(false);
            _games = next;
            Changed?.Invoke(this, EventArgs.Empty);
            return (entry, GameValidationError.None);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> RemoveAsync(string id, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_games.All(g => g.Id != id))
            {
                return false;
            }

            var next = _games.Where(g => g.Id != id).ToList();
            await _store.SaveAsync(next, cancellationToken).ConfigureAwait(false);
            _games = next;
        }
        finally
        {
            _gate.Release();
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public async Task MarkPlayedAsync(string id, DateTimeOffset when, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_games.All(g => g.Id != id))
            {
                return;
            }

            var next = _games.Select(g => g.Id == id ? g with { LastPlayedAt = when } : g).ToList();
            await _store.SaveAsync(next, cancellationToken).ConfigureAwait(false);
            _games = next;
        }
        finally
        {
            _gate.Release();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task<bool> SetHiddenAsync(string id, bool hidden, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_games.All(g => g.Id != id)) return false;
            var next = _games.Select(g => g.Id == id ? g with { Hidden = hidden } : g).ToList();
            await _store.SaveAsync(next, cancellationToken).ConfigureAwait(false);
            _games = next;
        }
        finally
        {
            _gate.Release();
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Brings the list in line with what the launchers report. New games are added visible; known ones keep their id,
    /// last-played time and hidden flag and only follow a changed title or target. A game that is gone from a launcher
    /// that was read successfully is dropped, unless the user hid it (so it stays hidden if it comes back). Entries added
    /// by hand and entries of a launcher that could not be read are never touched. Returns whether anything changed.
    /// </summary>
    public async Task<bool> ImportAsync(IReadOnlyList<GameScanResult> results, CancellationToken cancellationToken = default)
    {
        var changed = false;
        var statusChanged = false;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var next = _games.ToList();
            var readable = results.Where(r => r.Available).Select(r => r.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var result in results.Where(r => r.Available))
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var found in result.Games)
                {
                    var title = CleanTitle(found.Title);
                    if (GameValidator.Validate(title, found.Kind, found.Target, _fileExists) != GameValidationError.None) continue;
                    if (!seen.Add(found.ExternalId)) continue;

                    var index = next.FindIndex(g => g.Source == result.Source && g.ExternalId == found.ExternalId);
                    if (index >= 0)
                    {
                        var known = next[index];
                        var updated = known with { Kind = found.Kind, Target = found.Target };
                        // The title is only followed while it is still the one Lynk chose, not after a collision rename.
                        if (!TitleTaken(next, title, known.Id)) updated = updated with { Title = title };
                        if (updated != known) { next[index] = updated; changed = true; }
                        continue;
                    }

                    // The user already added this very program or link by hand: do not list it twice.
                    if (next.Any(g => g.Kind == found.Kind && string.Equals(g.Target, found.Target, StringComparison.OrdinalIgnoreCase))) continue;

                    // The TV finds a game on the streaming host by title, so titles must stay unique.
                    var unique = TitleTaken(next, title, null) ? CleanTitle($"{title} ({result.Source})") : title;
                    if (TitleTaken(next, unique, null)) continue;
                    next.Add(new GameEntry(GameValidator.NewId(), unique, found.Kind, found.Target, Source: result.Source, ExternalId: found.ExternalId));
                    changed = true;
                }

                var removed = next.RemoveAll(g => g.Source == result.Source && !g.Hidden && g.ExternalId is not null && !seen.Contains(g.ExternalId));
                changed |= removed > 0;
            }

            var updates = new Dictionary<string, GameUpdate>();
            foreach (var found in results.Where(r => r.Available).SelectMany(r => r.Games.Select(g => (r.Source, Game: g))))
            {
                if (found.Game.Update is null) continue;
                var entry = next.FirstOrDefault(g => g.Source == found.Source && g.ExternalId == found.Game.ExternalId);
                if (entry is not null) updates[entry.Id] = found.Game.Update;
            }
            // A launcher that could not be read says nothing about updates: keep what was known for its games.
            foreach (var (id, update) in _updates)
            {
                var entry = next.FirstOrDefault(g => g.Id == id);
                if (entry?.Source is { } source && !readable.Contains(source)) updates[id] = update;
            }
            statusChanged = updates.Count != _updates.Count || updates.Any(u => !_updates.TryGetValue(u.Key, out var old) || old != u.Value);
            _updates = updates;

            if (changed)
            {
                await _store.SaveAsync(next, cancellationToken).ConfigureAwait(false);
                _games = next;
            }
            if (!changed && !statusChanged) return false;
        }
        finally
        {
            _gate.Release();
        }
        if (changed) Changed?.Invoke(this, EventArgs.Empty);
        if (statusChanged) StatusChanged?.Invoke(this, EventArgs.Empty);
        return changed;
    }

    private static bool TitleTaken(IEnumerable<GameEntry> games, string title, string? exceptId)
        => games.Any(g => g.Id != exceptId && string.Equals(g.Title, title, StringComparison.OrdinalIgnoreCase));

    private static string CleanTitle(string title)
    {
        var clean = new string(title.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return clean.Length > GameValidator.MaxTitleLength ? clean[..GameValidator.MaxTitleLength].TrimEnd() : clean;
    }
}
