using System.Management;

namespace Lynk.PC.Infrastructure;

public enum CheckStatus { Ok, Warning, Problem }

public sealed record CompatibilityCheck(string Id, string Title, CheckStatus Status, string Detail);

/// <summary>Facts about this PC, gathered separately so the evaluation is a pure function.</summary>
public sealed record SystemFacts(
    int WindowsBuild,
    IReadOnlyList<string> GpuNames,
    IReadOnlyList<string> PrivateAddresses,
    SunshineStatus Sunshine);

public static class CompatibilityReport
{
    public const int MinimumWindowsBuild = 19041; // Windows 10 2004

    public static IReadOnlyList<CompatibilityCheck> Evaluate(SystemFacts f)
    {
        var checks = new List<CompatibilityCheck>();

        checks.Add(f.WindowsBuild >= MinimumWindowsBuild
            ? new("windows", "Windows version", CheckStatus.Ok, $"Windows build {f.WindowsBuild}.")
            : new("windows", "Windows version", CheckStatus.Problem,
                $"Windows build {f.WindowsBuild} is too old. Windows 10 version 2004 or newer is needed."));

        var encoder = f.GpuNames.Select(Encoder).FirstOrDefault(e => e is not null);
        checks.Add(encoder is not null
            ? new("gpu", "Video encoder", CheckStatus.Ok, $"{encoder} detected ({string.Join(", ", f.GpuNames)}).")
            : new("gpu", "Video encoder", CheckStatus.Warning,
                f.GpuNames.Count == 0
                    ? "No graphics adapter was detected. Streaming may fall back to slow software encoding."
                    : $"No NVIDIA, AMD or Intel hardware encoder recognised ({string.Join(", ", f.GpuNames)}). Streaming may fall back to slow software encoding."));

        checks.Add(f.PrivateAddresses.Count > 0
            ? new("network", "Home network", CheckStatus.Ok, $"Connected to a private network ({string.Join(", ", f.PrivateAddresses)}).")
            : new("network", "Home network", CheckStatus.Problem, "No private network address found. Connect this PC to your home network."));

        checks.Add(f.Sunshine.Installed
            ? new("sunshine", "Streaming host", CheckStatus.Ok,
                $"Sunshine {f.Sunshine.Version ?? "(unknown version)"} found" +
                (f.Sunshine.ServiceState is null ? "." : $", service {f.Sunshine.ServiceState}."))
            : new("sunshine", "Streaming host", CheckStatus.Warning,
                "Sunshine is not installed yet. It is needed before games can stream."));

        return checks;
    }

    public static string? Encoder(string gpuName)
    {
        if (gpuName.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)) return "NVIDIA NVENC";
        if (gpuName.Contains("AMD", StringComparison.OrdinalIgnoreCase) || gpuName.Contains("Radeon", StringComparison.OrdinalIgnoreCase)) return "AMD AMF";
        if (gpuName.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return "Intel Quick Sync";
        return null;
    }

    public static SystemFacts Gather()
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

        return new SystemFacts(
            Environment.OSVersion.Version.Build,
            gpus.Where(g => g.Length > 0).ToList(),
            NetworkInfo.PrivateIPv4Addresses().Select(a => a.Address.ToString()).Distinct().ToList(),
            SunshineDetector.Detect());
    }
}
