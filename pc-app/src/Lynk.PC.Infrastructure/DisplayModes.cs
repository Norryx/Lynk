using System.Runtime.InteropServices;
using Lynk.PC.Core;

namespace Lynk.PC.Infrastructure;

/// <summary>
/// Which picture sizes the main screen can switch to. The streaming host sets the screen to the size the TV asks for;
/// for a size the screen does not have, it streams the desktop as it is, ultrawide included.
/// </summary>
public static class DisplayModes
{
    private static readonly (int Width, int Height)[] Sizes = [(3840, 2160), (2560, 1440), (1920, 1080)];

    /// <summary>Height of the largest 16:9 size offered by the TV that the screen has, null when there is none or it cannot be read.</summary>
    public static int? MaxVideoHeight() => Largest(PrimaryScreenModes());

    /// <summary>Whether the main screen itself can switch to this size.</summary>
    public static bool Has(ScreenSize size) => PrimaryScreenModes().Contains((size.Width, size.Height));

    public static int? Largest(IEnumerable<(int Width, int Height)> modes)
    {
        var found = modes.ToHashSet();
        return Sizes.Where(found.Contains).Select(s => (int?)s.Height).FirstOrDefault();
    }

    private static IEnumerable<(int Width, int Height)> PrimaryScreenModes()
    {
        var mode = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
        for (var i = 0; EnumDisplaySettings(null, i, ref mode); i++) yield return ((int)mode.Width, (int)mode.Height);
    }

    // DEVMODEW; only the size fields are read, the rest is there to give the structure its layout.
    [StructLayout(LayoutKind.Explicit, CharSet = CharSet.Unicode, Size = 220)]
    private struct DevMode
    {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(172)] public uint Width;
        [FieldOffset(176)] public uint Height;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplaySettingsW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettings(string? device, int index, ref DevMode mode);
}
