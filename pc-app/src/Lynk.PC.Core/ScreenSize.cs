using System.Collections.Concurrent;
using System.Globalization;

namespace Lynk.PC.Core;

/// <summary>The size of a device's own screen, lying on its side. Written as "2400x1080".</summary>
public readonly record struct ScreenSize(int Width, int Height)
{
    /// <summary>The size comes from the network and ends up in a driver's settings, so only a plausible one is accepted.</summary>
    public static bool TryParse(string? text, out ScreenSize size)
    {
        size = default;
        var parts = (text ?? "").Split('x');
        if (parts.Length != 2
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var width)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var height)) return false;
        // 4096 is as wide as H.264 encoders go; video needs even numbers.
        if (width is < 1280 or > 4096 || height is < 640 or > 3000 || height > width || width % 2 != 0 || height % 2 != 0) return false;
        size = new ScreenSize(width, height);
        return true;
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Width}x{Height}");
}

/// <summary>What size each paired device last said its screen has. In memory only: a device says it again whenever it is open.</summary>
public sealed class DeviceScreens
{
    private readonly ConcurrentDictionary<string, ScreenSize> _sizes = new();

    /// <summary>Raised when a device has a different size than before, not on every report.</summary>
    public event EventHandler? Changed;

    public void Record(string deviceId, ScreenSize size)
    {
        if (_sizes.TryGetValue(deviceId, out var known) && known == size) return;
        _sizes[deviceId] = size;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public ScreenSize? Of(string deviceId) => _sizes.TryGetValue(deviceId, out var size) ? size : null;
}
