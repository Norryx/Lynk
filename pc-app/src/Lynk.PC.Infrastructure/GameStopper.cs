using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Lynk.PC.Core;
using Microsoft.Extensions.Logging;

namespace Lynk.PC.Infrastructure;

public sealed record RunningProcess(int Id, string? Path, int SessionId);

/// <summary>The operating system side of stopping a game, as an interface so the rules can be tested without killing anything.</summary>
public interface IProcessControl
{
    IReadOnlyList<RunningProcess> List();

    /// <summary>Asks the program to close its main window. False if it has none or the request could not be made.</summary>
    bool RequestClose(int id);

    bool Kill(int id);
    bool IsRunning(int id);
}

public sealed partial class WindowsProcessControl : IProcessControl
{
    private const uint QueryLimitedInformation = 0x1000;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageName(nint process, int flags, [Out] char[] name, ref int size);

    /// <summary>The image path needs only limited rights, so it is readable even for programs protected by an anti-cheat.</summary>
    private static string? ImagePath(int id)
    {
        var handle = OpenProcess(QueryLimitedInformation, false, id);
        if (handle == 0) return null;
        try
        {
            var buffer = new char[1024];
            var size = buffer.Length;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public IReadOnlyList<RunningProcess> List()
    {
        var result = new List<RunningProcess>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try { result.Add(new RunningProcess(p.Id, ImagePath(p.Id), p.SessionId)); }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { /* it exited, or is not ours to see */ }
            }
        }
        return result;
    }

    public bool RequestClose(int id)
    {
        try { using var p = Process.GetProcessById(id); return p.CloseMainWindow(); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception) { return false; }
    }

    public bool Kill(int id)
    {
        try { using var p = Process.GetProcessById(id); p.Kill(); return true; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception) { return false; }
    }

    public bool IsRunning(int id)
    {
        try { using var p = Process.GetProcessById(id); return !p.HasExited; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception) { return false; }
    }
}

/// <summary>
/// Closes a game by the programs that run from its own files: for a Steam game everything started from its install folder, for a
/// program added by path exactly that program. The folder comes from the launcher's manifest, never from a caller. It asks nicely
/// first (closing the window lets the game save), then ends what is left. Services (session 0) and Lynk itself are never touched.
/// </summary>
public sealed class GameStopper(
    GameScanners.SteamGameFiles steam,
    IProcessControl processes,
    TimeSpan? politeWait = null,
    TimeSpan? forcedWait = null,
    ILogger? logger = null,
    GameScanners.EpicScanner? epic = null,
    IWindowControl? windows = null,
    Action<string>? openLink = null) : IGameStopper
{
    public bool? IsRunning(GameEntry game)
        => Programs(game) is { } ids ? ids.Count > 0 : null;

    public bool IsClosing(GameEntry game)
    {
        if (windows is null || Programs(game) is not { Count: > 0 } ids) return false;
        return !windows.List().Any(w => ids.Contains(w.ProcessId));
    }

    private List<int>? Programs(GameEntry game)
    {
        if (GamePrograms.Matcher(game, steam, epic) is not { } belongs) return null;
        var own = Environment.ProcessId;
        return processes.List().Where(p => p.Id != own && p.SessionId != 0 && p.Path is not null && belongs(p.Path))
            .Select(p => p.Id).ToList();
    }

    public async Task<GameStopResult> StopAsync(GameEntry game, CancellationToken cancellationToken = default)
    {
        // The desktop has nothing to close; ending the session is all there is to it.
        if (game.Kind == GameKind.Desktop) return GameStopResult.NotRunning;
        if (game is { Source: GameEntry.BuiltInSource, ExternalId: GameEntry.BigPictureId })
        {
            // Only its full screen view: Steam itself was perhaps running before and may be downloading.
            if (openLink is null) return GameStopResult.Unsupported;
            try { openLink(GameScanners.BuiltInScanner.CloseBigPicture); }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                logger?.LogWarning(ex, "Steam Big Picture could not be closed");
                return GameStopResult.Failed;
            }
            return GameStopResult.Stopped;
        }
        if (Programs(game) is not { } running) return GameStopResult.Unsupported;
        if (running.Count == 0) return GameStopResult.NotRunning;
        logger?.LogInformation("Closing a game: {Count} program(s)", running.Count);

        foreach (var id in running) processes.RequestClose(id);
        running = await WaitUntilGoneAsync(running, politeWait ?? TimeSpan.FromSeconds(6), cancellationToken).ConfigureAwait(false);

        foreach (var id in running) processes.Kill(id);
        running = await WaitUntilGoneAsync(running, forcedWait ?? TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(false);

        if (running.Count > 0) logger?.LogWarning("{Count} program(s) of a game could not be closed", running.Count);
        return running.Count == 0 ? GameStopResult.Stopped : GameStopResult.Failed;
    }

    private async Task<List<int>> WaitUntilGoneAsync(List<int> ids, TimeSpan limit, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + limit;
        while (true)
        {
            ids = ids.Where(processes.IsRunning).ToList();
            if (ids.Count == 0 || DateTime.UtcNow >= deadline) return ids;
            await Task.Delay(100, ct).ConfigureAwait(false);
        }
    }
}

/// <summary>Which running programs are a game, judged by where their image file lives.</summary>
public static class GamePrograms
{
    public static Func<string, bool>? Matcher(GameEntry game, GameScanners.SteamGameFiles steam, GameScanners.EpicScanner? epic = null)
    {
        if (game.Source == "steam") return steam.InstallDirectory(game) is { } dir ? InFolder(dir) : null;

        if (game.Source == "epic")
        {
            var folder = game.ExternalId is { } app ? (epic ?? new GameScanners.EpicScanner()).InstallDirectory(app) : null;
            return IsGameFolder(folder) ? InFolder(folder!) : null;
        }

        // The program Lynk starts is only a starter; the game itself runs beside it.
        if (game.Source == "rockstar")
        {
            var folder = Path.GetDirectoryName(game.Target);
            return IsGameFolder(folder) ? InFolder(folder!) : null;
        }

        if (game.Kind == GameKind.Executable)
        {
            // Exactly the program that was added, not its folder: it may be a shortcut target somewhere shared.
            return path => string.Equals(path, game.Target, StringComparison.OrdinalIgnoreCase);
        }

        return null;
    }

    private static Func<string, bool> InFolder(string dir)
    {
        var prefix = dir.TrimEnd('\\') + "\\";
        return path => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Everything in the folder gets closed, so it must not be a whole drive or part of Windows.</summary>
    private static bool IsGameFolder(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Path.IsPathFullyQualified(dir)) return false;
        var full = Path.GetFullPath(dir).TrimEnd('\\');
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return Path.GetDirectoryName(full) is not null && !full.StartsWith(windows, StringComparison.OrdinalIgnoreCase);
    }
}
