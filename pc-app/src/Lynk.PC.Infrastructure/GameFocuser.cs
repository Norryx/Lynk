using System.Runtime.InteropServices;
using Lynk.PC.Core;
using Microsoft.Extensions.Logging;

namespace Lynk.PC.Infrastructure;

public sealed record AppWindow(nint Handle, int ProcessId);

/// <summary>Top-level windows and focus, as an interface so the rules can be tested without a desktop.</summary>
public interface IWindowControl
{
    /// <summary>Visible, unowned windows big enough to be a game or its splash screen (minimized ones included).</summary>
    IReadOnlyList<AppWindow> List();

    /// <summary>Restores and focuses the window. True only if it really ended up in front.</summary>
    bool Focus(nint handle);

    /// <summary>The window class in front, to tell in the log what was in the way.</summary>
    string ForegroundClass();
}

/// <summary>
/// Puts a newly opened game window in front. Games are started by the streaming host or by Lynk itself, both in the background, so
/// Windows would leave them behind whatever is in front. A game is recognized by its program's folder, whoever started it. Each
/// window is focused only once, so switching away from the game afterwards is respected.
/// </summary>
public sealed class GameFocuser(
    GameScanners.SteamGameFiles steam,
    IProcessControl processes,
    IWindowControl windows,
    ILogger? logger = null,
    GameScanners.EpicScanner? epic = null,
    Func<bool>? tvConnected = null)
{
    /// <summary>About a minute: a loading game may not answer for a while.</summary>
    public const int MaxAttempts = 60;

    private readonly HashSet<nint> _done = [];
    private readonly Dictionary<nint, int> _attempts = [];
    private bool _started;

    public async Task RunAsync(Func<IReadOnlyList<GameEntry>> games, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try { Check(games()); }
            catch (Exception ex) { logger?.LogWarning(ex, "Could not look for game windows"); }

            try { await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
    }

    /// <summary>One look at the open windows. Those already open at the first look are left as they are.</summary>
    public void Check(IReadOnlyList<GameEntry> games)
    {
        // A game left running is resumed without a new window, so a TV connecting looks at all windows again.
        if (tvConnected?.Invoke() == true)
        {
            _done.Clear();
            _attempts.Clear();
        }

        var open = windows.List();
        var fresh = open.Where(w => !_done.Contains(w.Handle)).ToList();
        if (!_started)
        {
            _started = true;
            _done.UnionWith(fresh.Select(w => w.Handle));
            return;
        }
        if (fresh.Count == 0) return;

        var paths = processes.List().Where(p => p.SessionId != 0 && p.Path is not null).ToDictionary(p => p.Id, p => p.Path!);
        var matchers = games.Select(g => GamePrograms.Matcher(g, steam, epic)).OfType<Func<string, bool>>().ToList();
        foreach (var window in fresh)
        {
            if (!paths.TryGetValue(window.ProcessId, out var path) || !matchers.Any(m => m(path)))
            {
                _done.Add(window.Handle);
            }
            else if (windows.Focus(window.Handle))
            {
                _done.Add(window.Handle);
                logger?.LogInformation("Brought a game window to the front");
            }
            else
            {
                var attempts = _attempts.GetValueOrDefault(window.Handle) + 1;
                _attempts[window.Handle] = attempts;
                if (attempts < MaxAttempts) continue;
                _done.Add(window.Handle);
                logger?.LogWarning("Windows did not let a game window come to the front, in front: {WindowClass}", windows.ForegroundClass());
            }
        }
    }
}

public sealed partial class WindowsWindowControl : IWindowControl
{
    private const uint OwnerWindow = 4;
    private const int Restore = 9;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput { public int X, Y; public uint Data, Flags, Time; public nint Extra; }

    // INPUT: the type, then a union whose largest member is the mouse one.
    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint Type; public MouseInput Mouse; }

    public static int InputSize => Marshal.SizeOf<Input>();

    private const uint KeyboardInput = 1, KeyUp = 2;
    private const ushort Escape = 0x1B;

    /// <summary>Task View, Alt+Tab, Start and Search keep the foreground to themselves until they are closed.</summary>
    public static bool IsShellOverlay(string windowClass)
        => windowClass is "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame" or "Windows.UI.Core.CoreWindow";

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetClassName(nint window, [Out] char[] name, int size);

    public string ForegroundClass()
    {
        var name = new char[256];
        return new string(name, 0, GetClassName(GetForegroundWindow(), name, name.Length));
    }

    private static void PressEscape()
    {
        // The key code shares its place in the union with the mouse X coordinate, the key flags with Y.
        var down = new Input { Type = KeyboardInput, Mouse = new MouseInput { X = Escape } };
        var up = new Input { Type = KeyboardInput, Mouse = new MouseInput { X = Escape, Y = (int)KeyUp } };
        SendInput(1, ref down, InputSize);
        SendInput(1, ref up, InputSize);
    }

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW")]
    private static partial nint FindWindowEx(nint parent, nint after, nint className, nint title);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint window, uint command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window, out Rect rect);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out int processId);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BringWindowToTop(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachThreadInput(uint from, uint to, [MarshalAs(UnmanagedType.Bool)] bool attach);

    [LibraryImport("user32.dll")]
    private static partial uint SendInput(uint count, ref Input input, int size);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    public IReadOnlyList<AppWindow> List()
    {
        var result = new List<AppWindow>();
        for (var w = FindWindowEx(0, 0, 0, 0); w != 0; w = FindWindowEx(0, w, 0, 0))
        {
            if (!IsWindowVisible(w) || GetWindow(w, OwnerWindow) != 0) continue;
            if (!IsIconic(w) && (!GetWindowRect(w, out var r) || r.Right - r.Left < 320 || r.Bottom - r.Top < 240)) continue;
            GetWindowThreadProcessId(w, out var id);
            result.Add(new AppWindow(w, id));
        }
        return result;
    }

    public bool Focus(nint handle)
    {
        if (IsIconic(handle)) ShowWindow(handle, Restore);
        if (GetForegroundWindow() == handle) return true;

        if (IsShellOverlay(ForegroundClass()))
        {
            PressEscape();
            Thread.Sleep(300);
        }

        // Windows lets a background program change the foreground only if it shares input with the window in front,
        // or made the last input. Do both; the mouse move is by zero pixels.
        var own = GetCurrentThreadId();
        var front = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        var attached = front != 0 && front != own && AttachThreadInput(own, front, true);
        try
        {
            var nudge = new Input { Mouse = new MouseInput { Flags = 0x0001 } };
            SendInput(1, ref nudge, InputSize);
            BringWindowToTop(handle);
            SetForegroundWindow(handle);
        }
        finally
        {
            if (attached) AttachThreadInput(own, front, false);
        }
        return GetForegroundWindow() == handle;
    }
}
