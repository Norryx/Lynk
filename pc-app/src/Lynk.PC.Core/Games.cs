using System.Security.Cryptography;

namespace Lynk.PC.Core;

public enum GameKind
{
    /// <summary>A program on this PC, started directly.</summary>
    Executable,

    /// <summary>A launcher link such as steam://rungameid/..., handed to the Windows shell.</summary>
    Uri,
}

/// <summary>
/// One launchable game. <see cref="Target"/> (a path or a link) exists only on the PC and is never
/// sent to a TV; the TV refers to a game by <see cref="Id"/> alone.
/// </summary>
public sealed record GameEntry(string Id, string Title, GameKind Kind, string Target, DateTimeOffset? LastPlayedAt = null);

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

    public GameCatalog(IGameStore store, Func<string, bool>? fileExists = null)
    {
        _store = store;
        _fileExists = fileExists ?? File.Exists;
    }

    public event EventHandler? Changed;

    public IReadOnlyList<GameEntry> Games => _games;

    public GameEntry? Find(string? id) => id is null ? null : _games.FirstOrDefault(g => g.Id == id);

    /// <summary>True when the entry can be started right now (a program must still exist; links are assumed fine).</summary>
    public bool IsLaunchable(GameEntry game) =>
        game.Kind == GameKind.Uri || _fileExists(game.Target);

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
}
