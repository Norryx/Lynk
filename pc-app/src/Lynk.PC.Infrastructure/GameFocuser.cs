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

    /// <summary>The window in front, if there is one.</summary>
    AppWindow? Foreground();

    /// <summary>The window's class, to tell in the log which window it was.</summary>
    string ClassOf(nint handle);

    string TitleOf(nint handle) => "";
}

/// <summary>
/// Puts a newly opened game window in front. Games are started by the streaming host or by Lynk itself, both in the background, so
/// Windows would leave them behind whatever is in front. A game is recognized by its program's folder, whoever started it. A
/// window is held in front only for its first seconds, so switching away from the game later is respected.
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

    /// <summary>Looks (about one a second) during which a focused window is taken back if it loses the front.</summary>
    public const int HoldLooks = 10;

    // A short-lived helper window that Rocket League opens after its own. Focusing it takes the front from the game,
    // which then ignores the controller until it is clicked.
    private const string HelperWindowClass = "D3DProxyWindow";

    private readonly HashSet<nint> _done = [];
    private readonly Dictionary<nint, int> _attempts = [];
    private bool _started;
    private AppWindow? _held;
    private int _holdLeft;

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
            _held = null;
        }

        var open = windows.List();
        var fresh = open.Where(w => !_done.Contains(w.Handle)).ToList();
        if (!_started)
        {
            _started = true;
            _done.UnionWith(fresh.Select(w => w.Handle));
            return;
        }
        Hold(open);
        if (fresh.Count == 0) return;

        var paths = processes.List().Where(p => p.SessionId != 0 && p.Path is not null).ToDictionary(p => p.Id, p => p.Path!);
        var matchers = games.Select(g => GamePrograms.Matcher(g, steam, epic)).OfType<Func<string, bool>>().ToList();
        foreach (var window in fresh)
        {
            if (!paths.TryGetValue(window.ProcessId, out var path) || !matchers.Any(m => m(path))
                || windows.ClassOf(window.Handle) == HelperWindowClass)
            {
                _done.Add(window.Handle);
            }
            else if (windows.Focus(window.Handle))
            {
                _done.Add(window.Handle);
                _held = window;
                _holdLeft = HoldLooks;
                logger?.LogInformation("Brought a game window to the front: {Program} {WindowClass}",
                    Path.GetFileName(path), windows.ClassOf(window.Handle));
            }
            else
            {
                var attempts = _attempts.GetValueOrDefault(window.Handle) + 1;
                _attempts[window.Handle] = attempts;
                if (attempts < MaxAttempts) continue;
                _done.Add(window.Handle);
                logger?.LogWarning("Windows did not let a game window come to the front, in front: {WindowClass}", FrontClass());
            }
        }
    }

    // A loading game may lose the front right after getting it, and then takes no controller input until it is clicked.
    private void Hold(IReadOnlyList<AppWindow> open)
    {
        if (_held is not { } held) return;
        if (--_holdLeft < 0 || !open.Any(w => w.Handle == held.Handle))
        {
            _held = null;
            return;
        }

        var front = windows.Foreground();
        // Another window of the same game is the game's own choice. Task View and Start were opened by the person.
        if (front?.ProcessId == held.ProcessId) return;
        var frontClass = front is null ? "" : windows.ClassOf(front.Handle);
        if (WindowsWindowControl.IsShellOverlay(frontClass)) return;

        var back = windows.Focus(held.Handle);
        logger?.LogInformation("A game window lost the front to {WindowClass}, taken back: {Success}", frontClass, back);
    }

    private string FrontClass() => windows.Foreground() is { } front ? windows.ClassOf(front.Handle) : "";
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

    public AppWindow? Foreground()
    {
        var window = GetForegroundWindow();
        if (window == 0) return null;
        GetWindowThreadProcessId(window, out var id);
        return new AppWindow(window, id);
    }

    public string ClassOf(nint handle)
    {
        var name = new char[256];
        return new string(name, 0, GetClassName(handle, name, name.Length));
    }

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetWindowText(nint window, [Out] char[] text, int size);

    public string TitleOf(nint handle)
    {
        var text = new char[256];
        return new string(text, 0, GetWindowText(handle, text, text.Length));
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

        if (IsShellOverlay(ClassOf(GetForegroundWindow())))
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
