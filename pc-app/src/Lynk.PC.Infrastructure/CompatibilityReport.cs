using Lynk.PC.Core;
using System.Management;

namespace Lynk.PC.Infrastructure;

public enum CheckStatus { Ok, Warning, Problem }

public sealed record CompatibilityCheck(string Id, string Title, CheckStatus Status, string Detail);

/// <summary>Facts about this PC, gathered separately so the evaluation is a pure function.</summary>
public sealed record SystemFacts(
    int WindowsBuild,
    IReadOnlyList<string> GpuNames,
    IReadOnlyList<string> PrivateAddresses,
    SunshineStatus Sunshine,
    bool? ControllerDriver = null,
    WakeFacts? Wake = null);

/// <summary>What Windows can tell about waking by network. Whether the BIOS and the adapter allow it cannot be read.</summary>
public sealed record WakeFacts(string? Mac, bool StartsWithWindows);

public static class CompatibilityReport
{
    public const int MinimumWindowsBuild = 19041; // Windows 10 2004

    private static string ServiceName(string state) => state switch
    {
        "Running" => Texts.Get("ServiceRunning"),
        "Stopped" => Texts.Get("ServiceStopped"),
        _ => state,
    };

    public static IReadOnlyList<CompatibilityCheck> Evaluate(SystemFacts f)
    {
        var checks = new List<CompatibilityCheck>();

        checks.Add(f.WindowsBuild >= MinimumWindowsBuild
            ? new("windows", Texts.Get("WindowsTitle"), CheckStatus.Ok, Texts.Get("WindowsBuild", f.WindowsBuild))
            : new("windows", Texts.Get("WindowsTitle"), CheckStatus.Problem,
                Texts.Get("WindowsOld", f.WindowsBuild)));

        var encoder = f.GpuNames.Select(Encoder).FirstOrDefault(e => e is not null);
        checks.Add(encoder is not null
            ? new("gpu", Texts.Get("EncoderTitle"), CheckStatus.Ok, Texts.Get("Encoder", encoder, string.Join(", ", f.GpuNames)))
            : new("gpu", Texts.Get("EncoderTitle"), CheckStatus.Warning,
                f.GpuNames.Count == 0
                    ? Texts.Get("NoGpu")
                    : Texts.Get("NoEncoder", string.Join(", ", f.GpuNames))));

        checks.Add(f.PrivateAddresses.Count > 0
            ? new("network", Texts.Get("NetworkTitle"), CheckStatus.Ok, Texts.Get("NetworkOk", string.Join(", ", f.PrivateAddresses)))
            : new("network", Texts.Get("NetworkTitle"), CheckStatus.Problem, Texts.Get("NetworkNone")));

        checks.Add(f.Sunshine.Installed
            ? new("sunshine", Texts.Get("StreamingHost"),
                f.Sunshine.ServiceState is "Stopped" or "StopPending" ? CheckStatus.Warning : CheckStatus.Ok,
                Texts.Get("SunshineFound", f.Sunshine.Version ?? Texts.Get("UnknownVersion"),
                    f.Sunshine.ServiceState is null ? "." : Texts.Get("Service", ServiceName(f.Sunshine.ServiceState))))
            : new("sunshine", Texts.Get("StreamingHost"), CheckStatus.Warning,
                Texts.Get("SunshineMissing")));

        if (f.ControllerDriver is { } driver)
        {
            checks.Add(driver
                ? new("controller", Texts.Get("ControllerTitle"), CheckStatus.Ok, Texts.Get("ControllerReady"))
                : new("controller", Texts.Get("ControllerTitle"), CheckStatus.Warning, Texts.Get("ControllerMissing")));
        }

        if (f.Wake is { } wake)
        {
            checks.Add(wake.Mac is null
                ? new("wake", Texts.Get("WakeTitle"), CheckStatus.Warning, Texts.Get("WakeNoAdapter"))
                : !wake.StartsWithWindows
                    ? new("wake", Texts.Get("WakeTitle"), CheckStatus.Warning, Texts.Get("WakeNoStartup"))
                    : new("wake", Texts.Get("WakeTitle"), CheckStatus.Ok, Texts.Get("WakeDepends", wake.Mac)));
        }

        return checks;
    }

    public static string? Encoder(string gpuName)
    {
        if (gpuName.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)) return "NVIDIA NVENC";
        if (gpuName.Contains("AMD", StringComparison.OrdinalIgnoreCase) || gpuName.Contains("Radeon", StringComparison.OrdinalIgnoreCase)) return "AMD AMF";
        if (gpuName.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return "Intel Quick Sync";
        return null;
    }

    /// <param name="startsWithWindows">Whether Lynk is registered to start with Windows.</param>
    public static SystemFacts Gather(bool startsWithWindows = false)
    {
        var gpus = new List<string>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
            foreach (var o in searcher.Get()) gpus.Add(o["Name"]?.ToString() ?? "");
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException)
        {
            // Reported as "no adapter detected" with a warning rather than failing the whole report.
        }

        var addresses = NetworkInfo.PrivateIPv4Addresses();
        return new SystemFacts(
            Environment.OSVersion.Version.Build,
            gpus.Where(g => g.Length > 0).ToList(),
            addresses.Select(a => a.Address.ToString()).Distinct().ToList(),
            SunshineDetector.Detect(),
            GamepadDriverDetector.IsInstalled(),
            new WakeFacts(NetworkInfo.WakeTargetFor(addresses.FirstOrDefault()?.Address)?.Mac, startsWithWindows));
    }
}
