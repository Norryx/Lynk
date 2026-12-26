using System.Runtime.InteropServices;
using System.Text;

namespace Lynk.PC.Infrastructure;

/// <summary>
/// Keeps the virtual screen switched off outside a stream. Windows puts a newly installed screen onto the
/// desktop, where the pointer and windows would disappear onto something nobody can see.
/// </summary>
public static class DisplayTopology
{
    private const uint OnlyActivePaths = 2;
    private const uint TopologyExtend = 0x04;
    private const uint UseSupplied = 0x20;
    private const uint Apply = 0x80;
    private const uint SaveToDatabase = 0x200;
    private const uint AllowChanges = 0x400;
    private const uint NoMode = 0xffffffff;
    private const uint SourceMode = 1;

    /// <summary>
    /// Takes the virtual screen off the desktop and keeps it off. If it is the only screen in use (the host
    /// stopped during a stream with the monitor turned off), the real monitor is brought back first.
    /// False when Windows refused.
    /// </summary>
    public static bool DeactivateVirtual()
    {
        if (!Query(out var paths, out var modes)) return false;
        var real = paths.Where(p => !IsVirtual(p)).ToArray();
        if (real.Length == paths.Length) return true;

        if (real.Length == 0)
        {
            if (SetDisplayConfig(0, null, 0, null, Apply | TopologyExtend) != 0) return false;
            if (!Query(out paths, out modes)) return false;
            real = paths.Where(p => !IsVirtual(p)).ToArray();
            if (real.Length == 0) return false;
        }

        // Only the modes the remaining screens use may be passed on, so renumber them.
        var kept = new List<ModeInfo>();
        uint Keep(uint index)
        {
            if (index == NoMode || index >= modes.Length) return NoMode;
            kept.Add(modes[index]);
            return (uint)kept.Count - 1;
        }
        for (var i = 0; i < real.Length; i++)
        {
            real[i].SourceModeIndex = Keep(real[i].SourceModeIndex);
            real[i].TargetModeIndex = Keep(real[i].TargetModeIndex);
        }

        // One screen has to sit at the desktop's origin; the virtual one may have been the primary.
        var sources = Enumerable.Range(0, kept.Count).Where(i => kept[i].Type == SourceMode).ToList();
        if (sources.Count > 0 && !sources.Any(i => kept[i].X == 0 && kept[i].Y == 0))
        {
            var (x, y) = (kept[sources[0]].X, kept[sources[0]].Y);
            foreach (var i in sources)
            {
                var moved = kept[i];
                moved.X -= x;
                moved.Y -= y;
                kept[i] = moved;
            }
        }

        return SetDisplayConfig((uint)real.Length, real, (uint)kept.Count, [.. kept],
            Apply | UseSupplied | AllowChanges | SaveToDatabase) == 0;
    }

    /// <summary>True when the virtual screen is the only one Windows is using.</summary>
    public static bool OnlyVirtualActive() => Query(out var paths, out _) && paths.Length > 0 && paths.All(IsVirtual);

    private static bool Query(out PathInfo[] paths, out ModeInfo[] modes)
    {
        paths = [];
        modes = [];
        if (GetDisplayConfigBufferSizes(OnlyActivePaths, out var pathCount, out var modeCount) != 0) return false;
        var foundPaths = new PathInfo[pathCount];
        var foundModes = new ModeInfo[modeCount];
        if (QueryDisplayConfig(OnlyActivePaths, ref pathCount, foundPaths, ref modeCount, foundModes, IntPtr.Zero) != 0) return false;
        paths = foundPaths[..(int)pathCount];
        modes = foundModes[..(int)modeCount];
        return true;
    }

    private static bool IsVirtual(PathInfo path)
    {
        // DISPLAYCONFIG_TARGET_DEVICE_NAME: a 20 byte header, then fields up to the device path at byte 164.
        var request = new byte[420];
        BitConverter.TryWriteBytes(request.AsSpan(0), 2u);
        BitConverter.TryWriteBytes(request.AsSpan(4), (uint)request.Length);
        BitConverter.TryWriteBytes(request.AsSpan(8), path.TargetAdapter);
        BitConverter.TryWriteBytes(request.AsSpan(16), path.TargetId);
        if (DisplayConfigGetDeviceInfo(request) != 0) return false;
        var device = Encoding.Unicode.GetString(request, 164, request.Length - 164);
        return device.Contains("#" + VirtualDisplay.EdidMaker, StringComparison.OrdinalIgnoreCase);
    }

    // DISPLAYCONFIG_PATH_INFO and DISPLAYCONFIG_MODE_INFO: only the fields used here; the size keeps the rest.
    [StructLayout(LayoutKind.Explicit, Size = 72)]
    private struct PathInfo
    {
        [FieldOffset(12)] public uint SourceModeIndex;
        [FieldOffset(20)] public long TargetAdapter;
        [FieldOffset(28)] public uint TargetId;
        [FieldOffset(32)] public uint TargetModeIndex;
    }

    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private struct ModeInfo
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(28)] public int X;
        [FieldOffset(32)] public int Y;
    }

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [In, Out] PathInfo[] paths,
        ref uint modeCount, [In, Out] ModeInfo[] modes, IntPtr topology);

    [DllImport("user32.dll")]
    private static extern int SetDisplayConfig(uint pathCount, PathInfo[]? paths, uint modeCount, ModeInfo[]? modes, uint flags);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo([In, Out] byte[] request);
}
