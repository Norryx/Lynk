using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Lynk.PC.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace Lynk.PC.Infrastructure;

/// <summary>A pinned release of the virtual display driver (VirtualDrivers/Virtual-Display-Driver, MIT).</summary>
public sealed record VirtualDisplayRelease(string Version, Uri DownloadUrl, string Sha256Hex);

/// <summary>
/// A screen that exists only for the TV: the streaming host switches it on for a stream, at the size and rate
/// the TV asks for, and off again afterwards.
/// </summary>
public static class VirtualDisplay
{
    public const string HardwareId = @"Root\MttVDD";

    /// <summary>The maker code in the virtual screen's monitor description (EDID).</summary>
    public const string EdidMaker = "MTT";

    public const string SettingsKey = @"SOFTWARE\MikeTheTech\VirtualDisplayDriver";

    /// <summary>Writable by administrators only; the driver reads its settings from here.</summary>
    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Lynk", "virtual-display");

    /// <summary>True when any copy of the driver has a device. Lynk never replaces or reconfigures one it finds.</summary>
    public static bool IsInstalled() => Instances().Any();

    /// <summary>Windows' ids of the driver's devices, for example ROOT\DISPLAY\0000.</summary>
    public static IEnumerable<string> Instances()
    {
        using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\ROOT");
        if (root is null) yield break;
        foreach (var name in root.GetSubKeyNames())
        {
            using var device = root.OpenSubKey(name);
            foreach (var instance in device?.GetSubKeyNames() ?? [])
            {
                using var key = device!.OpenSubKey(instance);
                if (key?.GetValue("HardwareID") is string[] ids && ids.Contains(HardwareId, StringComparer.OrdinalIgnoreCase))
                    yield return $@"ROOT\{name}\{instance}";
            }
        }
    }

    /// <summary>Whether the screen Lynk set up has this size. False for a copy of the driver Lynk did not install.</summary>
    public static bool Offers(ScreenSize size, string? directory = null)
    {
        try
        {
            return Has(XDocument.Load(Path.Combine(directory ?? DefaultDirectory, "vdd_settings.xml")), size);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return false;
        }
    }

    /// <summary>The driver's current settings with these sizes added. Nothing that is there is changed or removed.</summary>
    public static string AddSizes(string settings, IEnumerable<ScreenSize> sizes)
    {
        var document = XDocument.Parse(settings);
        var changed = false;
        foreach (var size in sizes.Where(s => !Has(document, s)))
        {
            document.Root!.Element("resolutions")!.Add(Resolution(size.Width, size.Height));
            changed = true;
        }
        return changed ? document.ToString() : settings;
    }

    private static bool Has(XDocument settings, ScreenSize size) =>
        settings.Root?.Element("resolutions")?.Elements("resolution").Any(r =>
            r.Element("width")?.Value.Trim() == $"{size.Width}" && r.Element("height")?.Value.Trim() == $"{size.Height}") == true;

    // The rate here is only the first one; the global list above applies to every size.
    private static XElement Resolution(int width, int height) =>
        new("resolution", new XElement("width", width), new XElement("height", height), new XElement("refresh_rate", 60));

    /// <summary>
    /// The package's own settings with the sizes and frame rates the TV offers; everything else stays as shipped.
    /// </summary>
    public static string SettingsXml(string shipped)
    {
        var document = XDocument.Parse(shipped);
        var root = document.Root!;
        root.Element("global")!.ReplaceNodes(
            new[] { 30, 60, 90, 100, 120 }.Select(rate => new XElement("g_refresh_rate", rate)));
        root.Element("resolutions")!.ReplaceNodes(
            new[] { (Width: 1920, Height: 1080), (Width: 2560, Height: 1440), (Width: 3840, Height: 2160) }.Select(size =>
                Resolution(size.Width, size.Height)));
        return document.ToString();
    }

    /// <summary>The streaming host's id for the virtual screen, from the device list it last wrote to its log.</summary>
    public static string? FindDeviceId(string log)
    {
        const string header = "Currently available display devices:";
        var start = log.LastIndexOf(header, StringComparison.Ordinal);
        if (start < 0) return null;
        start = log.IndexOf('[', start + header.Length);
        if (start < 0) return null;

        // The list ends at the first closing bracket in the first column.
        var end = log.IndexOf("\n]", start, StringComparison.Ordinal);
        if (end < 0) return null;
        try
        {
            using var document = JsonDocument.Parse(log[start..(end + 2)]);
            foreach (var device in document.RootElement.EnumerateArray())
            {
                if (device.TryGetProperty("edid", out var edid) && edid.ValueKind == JsonValueKind.Object &&
                    edid.TryGetProperty("manufacturer_id", out var maker) && maker.GetString() == EdidMaker &&
                    device.TryGetProperty("device_id", out var id))
                {
                    return id.GetString();
                }
            }
        }
        catch (JsonException)
        {
            // A half-written log: the caller reads it again.
        }
        return null;
    }
}

/// <summary>
/// Downloads and installs the driver. Meant to run inside the already elevated setup step, into a folder only
/// administrators can write, so nothing can be swapped between the hash check and the install.
/// </summary>
public sealed class VirtualDisplayInstaller(
    VirtualDisplayRelease release, IFileDownloader downloader, Func<bool> isInstalled,
    Func<string, bool> createDevice, Action<string> setSettingsFolder, string directory,
    ILogger<VirtualDisplayInstaller>? logger = null, Func<bool>? restartDevice = null)
{
    /// <summary>
    /// True when the driver is present afterwards, or already was, and its screen has the <paramref name="sizes"/>.
    /// </summary>
    public async Task<bool> EnsureInstalledAsync(IReadOnlyList<ScreenSize> sizes, CancellationToken cancellationToken = default)
    {
        if (isInstalled()) return sizes.Count == 0 || AddSizes(sizes);

        var zip = Path.Combine(directory, "driver.zip");
        try
        {
            Directory.CreateDirectory(directory);
            await downloader.DownloadAsync(release.DownloadUrl, zip, cancellationToken).ConfigureAwait(false);
            var bytes = await File.ReadAllBytesAsync(zip, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(bytes)), release.Sha256Hex, StringComparison.OrdinalIgnoreCase))
            {
                logger?.LogError("Virtual display driver download hash mismatch");
                return false;
            }

            var driver = Path.Combine(directory, "driver");
            ZipFile.ExtractToDirectory(new MemoryStream(bytes), driver, overwriteFiles: true);
            var inf = Directory.EnumerateFiles(driver, "MttVDD.inf", SearchOption.AllDirectories).FirstOrDefault();
            var shipped = Directory.EnumerateFiles(driver, "vdd_settings.xml", SearchOption.AllDirectories).FirstOrDefault();
            if (inf is null || shipped is null) return false;

            var settings = VirtualDisplay.AddSizes(
                VirtualDisplay.SettingsXml(await File.ReadAllTextAsync(shipped, cancellationToken).ConfigureAwait(false)), sizes);
            await File.WriteAllTextAsync(Path.Combine(directory, "vdd_settings.xml"), settings, cancellationToken).ConfigureAwait(false);
            setSettingsFolder(directory);
            return createDevice(inf);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException
                                       or TaskCanceledException or System.ComponentModel.Win32Exception or System.Xml.XmlException)
        {
            logger?.LogWarning(ex, "Virtual display driver install failed");
            return false;
        }
        finally
        {
            try { File.Delete(zip); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The driver reads its settings only when its device starts, so a change needs a restart of the device.</summary>
    private bool AddSizes(IReadOnlyList<ScreenSize> sizes)
    {
        // Missing for a copy of the driver that Lynk did not install, and that one stays as it is.
        var path = Path.Combine(directory, "vdd_settings.xml");
        if (!File.Exists(path)) return false;
        try
        {
            var before = File.ReadAllText(path);
            var after = VirtualDisplay.AddSizes(before, sizes);
            if (after == before) return true;
            File.WriteAllText(path, after);
            if (restartDevice?.Invoke() == true) return true;
            logger?.LogWarning("The virtual screen did not restart with its new sizes");
            File.WriteAllText(path, before);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            logger?.LogWarning(ex, "The sizes of the virtual screen could not be changed");
            return false;
        }
    }

    public static void SetSettingsFolder(string folder)
    {
        using var key = Registry.LocalMachine.CreateSubKey(VirtualDisplay.SettingsKey);
        key.SetValue("VDDPATH", folder);
    }
}
