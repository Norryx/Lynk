using System.Diagnostics;
using System.Text.Json;
using Lynk.PC.Core;
using Microsoft.Extensions.Logging;

namespace Lynk.PC.Infrastructure;

/// <summary>
/// The game list as JSON with crash-safe writes (temp file, then swap with a .bak). It holds
/// titles and paths only, so it is not encrypted. A corrupt file is moved aside and treated as empty.
/// </summary>
public sealed class JsonGameStore : IGameStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    private readonly string _path;
    private readonly ILogger<JsonGameStore>? _logger;

    public JsonGameStore(string path, ILogger<JsonGameStore>? logger = null)
    {
        _path = path;
        _logger = logger;
    }

    public async Task<IReadOnlyList<GameEntry>> LoadAsync(CancellationToken cancellationToken = default)
    {
        foreach (var candidate in new[] { _path, _path + ".bak" })
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                await using var stream = File.OpenRead(candidate);
                var games = await JsonSerializer.DeserializeAsync<List<GameEntry>>(stream, Options, cancellationToken).ConfigureAwait(false);
                if (games is not null) return games.Where(g => g is not null && !string.IsNullOrEmpty(g.Id)).ToList();
            }
            catch (JsonException ex)
            {
                _logger?.LogWarning(ex, "Game list {Path} is unreadable", candidate);
            }
        }

        if (File.Exists(_path))
        {
            File.Move(_path, _path + ".corrupt-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss"), overwrite: true);
        }
        return [];
    }

    public async Task SaveAsync(IReadOnlyList<GameEntry> games, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            await JsonSerializer.SerializeAsync(stream, games, Options, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        if (File.Exists(_path)) File.Replace(temp, _path, _path + ".bak");
        else File.Move(temp, _path);
    }
}

/// <summary>
/// Starts games from the per-user process, so they appear on the signed-in desktop (never Session 0).
/// Programs: success means the process is alive after a short grace period or exited with code 0.
/// Links: success means the shell accepted the link. It never claims a window is visible.
/// </summary>
public sealed class ShellGameLauncher : IGameLauncher
{
    public static readonly TimeSpan DefaultGrace = TimeSpan.FromSeconds(3);

    private readonly TimeSpan _grace;
    private readonly ILogger<ShellGameLauncher>? _logger;

    public ShellGameLauncher(TimeSpan? grace = null, ILogger<ShellGameLauncher>? logger = null)
    {
        _grace = grace ?? DefaultGrace;
        _logger = logger;
    }

    public async Task<LaunchOutcome> LaunchAsync(GameEntry game, CancellationToken cancellationToken)
    {
        if (game.Kind == GameKind.Desktop) return new LaunchOutcome.Started(); // it is always there
        try
        {
            var info = game.Kind == GameKind.Executable
                ? new ProcessStartInfo(game.Target)
                {
                    WorkingDirectory = Path.GetDirectoryName(game.Target) ?? "",
                    // The shell resolves .lnk shortcuts; direct start is used for plain programs.
                    UseShellExecute = Path.GetExtension(game.Target).Equals(".lnk", StringComparison.OrdinalIgnoreCase),
                }
                : new ProcessStartInfo(game.Target) { UseShellExecute = true };

            using var process = Process.Start(info);
            if (game.Kind == GameKind.Uri || process is null)
            {
                return new LaunchOutcome.Started();
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_grace);
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new LaunchOutcome.Started(); // still running after the grace period
            }

            return process.ExitCode == 0
                ? new LaunchOutcome.Started()
                : new LaunchOutcome.Failed(LaunchErrorCodes.Failed);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            _logger?.LogWarning(ex, "Could not start game {GameId}", game.Id);
            return new LaunchOutcome.Failed(LaunchErrorCodes.Failed);
        }
    }
}
