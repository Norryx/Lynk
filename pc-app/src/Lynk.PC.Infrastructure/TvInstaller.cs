using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace Lynk.PC.Infrastructure;

/// <summary>A device on the local network that answers to Android's network debugging.</summary>
public sealed record TvCandidate(string Address, int? ConnectPort, int? PairingPort);

public enum TvInstallResult
{
    Installed,
    InstalledNotStarted,
    InvalidAddress,
    InvalidCode,
    PairingPortNeeded,
    PairingFailed,
    CannotConnect,
    ConnectPortNeeded,
    NotApproved,
    NotSupported,
    NoTvApp,
    NoPhoneApp,
    DifferentSignature,
    NewerAlreadyInstalled,
    NoSpace,
    Failed,
}

/// <summary>The two Android apps. A file may be missing; that only matters when the device needs it.</summary>
public sealed record AndroidApps(string Tv, string Phone);

public sealed record TvInstallOutcome(TvInstallResult Result, string Detail = "");

/// <summary>
/// Installs the Lynk app that belongs on a TV, a phone or a tablet over Android's network debugging, which the
/// owner of the device has to switch on and approve there. Nothing is ever uninstalled from it.
/// </summary>
public sealed partial class TvInstaller(IAdbRunner adb, Func<TimeSpan, CancellationToken, Task>? delay = null, ILogger? logger = null)
{
    public const int LegacyPort = 5555;
    private static readonly TimeSpan Short = TimeSpan.FromSeconds(15);
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    /// <summary>How long the user has to accept the question on the TV.</summary>
    public int ApprovalAttempts { get; init; } = 30;

    /// <summary>How many seconds a device that was just paired has to say where it can be reached.</summary>
    public int AnnounceAttempts { get; init; } = 10;

    public async Task<IReadOnlyList<TvCandidate>> FindAsync(
        Func<CancellationToken, Task<IReadOnlyList<string>>>? scan = null, CancellationToken ct = default)
    {
        var found = ParseServices((await adb.RunAsync(["mdns", "services"], Short, ct).ConfigureAwait(false)).Output);
        foreach (var address in await (scan ?? ScanLocalNetworkAsync)(ct).ConfigureAwait(false))
        {
            if (found.All(c => c.Address != address)) found.Add(new TvCandidate(address, LegacyPort, null));
        }
        return found;
    }

    public async Task<TvInstallOutcome> InstallAsync(string address, string? code, AndroidApps apps,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var outcome = await RunAsync(address, code, apps, progress, ct).ConfigureAwait(false);
        logger?.LogInformation("Adding a device: {Result} {Detail}", outcome.Result, outcome.Detail);
        return outcome;
    }

    private async Task<TvInstallOutcome> RunAsync(string address, string? code, AndroidApps apps,
        IProgress<string>? progress, CancellationToken ct)
    {
        if (!TryParseAddress(address, out var ip, out var port)) return new(TvInstallResult.InvalidAddress);
        code = code?.Trim() ?? "";
        if (code.Length > 0 && !CodePattern().IsMatch(code)) return new(TvInstallResult.InvalidCode);

        var services = ParseServices((await adb.RunAsync(["mdns", "services"], Short, ct).ConfigureAwait(false)).Output);
        var known = services.FirstOrDefault(c => c.Address == ip);

        if (code.Length > 0)
        {
            progress?.Report("pairing");
            var pairingPort = port ?? known?.PairingPort;
            if (pairingPort is null) return new(TvInstallResult.PairingPortNeeded);
            var paired = await adb.RunAsync(["pair", $"{ip}:{pairingPort}", code], Short, ct).ConfigureAwait(false);
            if (!paired.Output.Contains("Successfully paired", StringComparison.OrdinalIgnoreCase))
                return new(TvInstallResult.PairingFailed, paired.Output.Trim());
            // The connect port is a different one and is announced only after pairing on some TVs.
            progress?.Report("connecting");
            var reached = await WaitForPairedAsync(ip, GuidPattern().Match(paired.Output).Groups["guid"].Value, ct).ConfigureAwait(false);
            if (reached is null) return new(TvInstallResult.ConnectPortNeeded);
            return await InstallOnAsync(reached, apps, progress, ct).ConfigureAwait(false);
        }

        progress?.Report("connecting");
        // A device paired earlier may be connected already, under a name instead of an address.
        if (port is null && known?.ConnectPort is null && await ConnectedNameAsync(ip, ct).ConfigureAwait(false) is { } name)
        {
            logger?.LogInformation("Adding a device: using the connection adb already has");
            return await InstallOnAsync(name, apps, progress, ct, disconnect: false).ConfigureAwait(false);
        }
        return await InstallOnAsync($"{ip}:{port ?? known?.ConnectPort ?? LegacyPort}", apps, progress, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// After pairing the device is reached on another port, which it announces a moment later, or adb connects to
    /// it by itself and lists it under the name from the pairing. Null when neither happens.
    /// </summary>
    private async Task<string?> WaitForPairedAsync(string ip, string guid, CancellationToken ct)
    {
        for (var attempt = 0; attempt < AnnounceAttempts; attempt++)
        {
            if (attempt > 0) await _delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
            if (guid.Length > 0 && (await ConnectedNamesAsync(ct).ConfigureAwait(false))
                .FirstOrDefault(n => n.StartsWith(guid, StringComparison.Ordinal)) is { } name)
            {
                logger?.LogInformation("Adding a device: adb connected by itself after pairing");
                return name;
            }
            var services = ParseServices((await adb.RunAsync(["mdns", "services"], Short, ct).ConfigureAwait(false)).Output);
            if (services.FirstOrDefault(c => c.Address == ip)?.ConnectPort is { } port)
            {
                logger?.LogInformation("Adding a device: the device announced its port after pairing");
                return $"{ip}:{port}";
            }
        }
        logger?.LogWarning("Adding a device: paired, but the device did not say where it can be reached");
        return null;
    }

    /// <summary>Devices adb found and connected on its own; their serial is a service name, not an address.</summary>
    private async Task<List<string>> ConnectedNamesAsync(CancellationToken ct) =>
        [.. (await adb.RunAsync(["devices"], Short, ct).ConfigureAwait(false)).Output.Split('\n')
            .Select(line => line.Trim().Split('\t'))
            .Where(parts => parts.Length == 2 && parts[1] == "device" && parts[0].Contains("._adb-tls-connect._tcp", StringComparison.Ordinal))
            .Select(parts => parts[0])];

    private async Task<string?> ConnectedNameAsync(string ip, CancellationToken ct)
    {
        foreach (var name in await ConnectedNamesAsync(ct).ConfigureAwait(false))
        {
            // The name does not say the address, so the device is asked: installing on another one would be worse than failing.
            var own = await adb.RunAsync(["-s", name, "shell", "ip", "-4", "addr"], Short, ct).ConfigureAwait(false);
            if (own.Output.Contains($"inet {ip}/", StringComparison.Ordinal)) return name;
        }
        return null;
    }

    private async Task<TvInstallOutcome> InstallOnAsync(string serial, AndroidApps apps, IProgress<string>? progress,
        CancellationToken ct, bool disconnect = true)
    {
        // A serial that is a name is connected already and cannot be passed to "connect".
        if (TryParseAddress(serial, out _, out _)
            && await ConnectAsync(serial, progress, ct).ConfigureAwait(false) is { } problem) return problem;

        try
        {
            var features = await adb.RunAsync(["-s", serial, "shell", "pm", "list", "features"], Short, ct).ConfigureAwait(false);
            if (features.ExitCode != 0) return new(TvInstallResult.CannotConnect, features.Output.Trim());
            var tv = features.Output.Contains("android.software.leanback", StringComparison.Ordinal);
            // Watches and cars answer to adb too, and neither app is for them.
            if (!tv && (features.Output.Contains("android.hardware.type.", StringComparison.Ordinal)
                || !features.Output.Contains("android.hardware.touchscreen", StringComparison.Ordinal)))
                return new(TvInstallResult.NotSupported);
            var (apkPath, package) = tv ? (apps.Tv, "com.lynk.tv") : (apps.Phone, "com.lynk.mobile");
            if (!File.Exists(apkPath)) return new(tv ? TvInstallResult.NoTvApp : TvInstallResult.NoPhoneApp);

            progress?.Report("installing");
            var install = await adb.RunAsync(["-s", serial, "install", "-r", apkPath], TimeSpan.FromMinutes(5), ct)
                .ConfigureAwait(false);
            if (install.ExitCode != 0 || !install.Output.Contains("Success", StringComparison.Ordinal))
                return new(Classify(install.Output), install.Output.Trim());

            progress?.Report("starting");
            var start = await adb.RunAsync(["-s", serial, "shell", "am", "start", "-n", $"{package}/.MainActivity"], Short, ct)
                .ConfigureAwait(false);
            return start.ExitCode == 0 && !start.Output.Contains("Error", StringComparison.Ordinal)
                ? new(TvInstallResult.Installed)
                : new(TvInstallResult.InstalledNotStarted, start.Output.Trim());
        }
        finally
        {
            if (disconnect) await adb.RunAsync(["disconnect", serial], Short, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Null when the TV is ready for commands.</summary>
    private async Task<TvInstallOutcome?> ConnectAsync(string serial, IProgress<string>? progress, CancellationToken ct)
    {
        var last = "";
        var waiting = false;
        for (var attempt = 0; attempt < ApprovalAttempts; attempt++)
        {
            // adb reports a refused or unanswered connection in words, with exit code 0.
            last = (await adb.RunAsync(["connect", serial], Short, ct).ConfigureAwait(false)).Output.Trim();
            var state = (await adb.RunAsync(["-s", serial, "get-state"], Short, ct).ConfigureAwait(false)).Output.Trim();
            if (state == "device") return null;

            var asking = (last + state).Contains("unauthorized", StringComparison.OrdinalIgnoreCase)
                || (last + state).Contains("failed to authenticate", StringComparison.OrdinalIgnoreCase);
            if (!asking && !waiting) return new(TvInstallResult.CannotConnect, last);
            if (!waiting)
            {
                waiting = true;
                progress?.Report("approve");
            }
            await _delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
        }
        await adb.RunAsync(["disconnect", serial], Short, CancellationToken.None).ConfigureAwait(false);
        return new(TvInstallResult.NotApproved, last);
    }

    private static TvInstallResult Classify(string output)
    {
        if (output.Contains("INSTALL_FAILED_UPDATE_INCOMPATIBLE", StringComparison.Ordinal)) return TvInstallResult.DifferentSignature;
        if (output.Contains("INSTALL_FAILED_VERSION_DOWNGRADE", StringComparison.Ordinal)) return TvInstallResult.NewerAlreadyInstalled;
        if (output.Contains("INSTALL_FAILED_INSUFFICIENT_STORAGE", StringComparison.Ordinal)) return TvInstallResult.NoSpace;
        return TvInstallResult.Failed;
    }

    /// <summary>"192.168.1.20" or "192.168.1.20:37123", private addresses only.</summary>
    public static bool TryParseAddress(string? text, out string ip, out int? port)
    {
        ip = "";
        port = null;
        var parts = (text ?? "").Trim().Split(':');
        if (parts.Length > 2 || parts[0].Count(c => c == '.') != 3) return false;
        if (!IPAddress.TryParse(parts[0], out var parsed) || parsed.AddressFamily != AddressFamily.InterNetwork) return false;
        if (!IsPrivate(parsed)) return false;
        if (parts.Length == 2)
        {
            if (!int.TryParse(parts[1], out var number) || number is < 1 or > 65535) return false;
            port = number;
        }
        ip = parsed.ToString();
        return true;
    }

    private static bool IsPrivate(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return b[0] == 10 || (b[0] == 192 && b[1] == 168) || (b[0] == 172 && b[1] is >= 16 and <= 31);
    }

    public static List<TvCandidate> ParseServices(string output)
    {
        var found = new Dictionary<string, TvCandidate>();
        foreach (Match match in ServicePattern().Matches(output))
        {
            if (!TryParseAddress(match.Groups["address"].Value, out var ip, out var port)) continue;
            var candidate = found.GetValueOrDefault(ip) ?? new TvCandidate(ip, null, null);
            found[ip] = match.Groups["kind"].Value == "-tls-pairing"
                ? candidate with { PairingPort = port }
                : candidate with { ConnectPort = port };
        }
        return [.. found.Values];
    }

    /// <summary>Addresses in this PC's /24 networks that listen on the classic network debugging port.</summary>
    private static async Task<IReadOnlyList<string>> ScanLocalNetworkAsync(CancellationToken ct)
    {
        var own = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.GetIPProperties().GatewayAddresses.Count > 0)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && IsPrivate(a))
            .ToList();
        var targets = own.SelectMany(a =>
        {
            var b = a.GetAddressBytes();
            return Enumerable.Range(1, 254).Select(host => $"{b[0]}.{b[1]}.{b[2]}.{host}");
        }).Distinct().Except(own.Select(a => a.ToString()));

        var probes = targets.Select(async address =>
        {
            using var client = new TcpClient();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromMilliseconds(500));
            try
            {
                await client.ConnectAsync(address, LegacyPort, limit.Token).ConfigureAwait(false);
                return address;
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException)
            {
                return null;
            }
        });
        var results = await Task.WhenAll(probes).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return results.OfType<string>().ToList();
    }

    [GeneratedRegex(@"_adb(?<kind>-tls-connect|-tls-pairing)?\._tcp\S*\s+(?<address>\d+\.\d+\.\d+\.\d+:\d+)")]
    private static partial Regex ServicePattern();

    [GeneratedRegex(@"\[guid=(?<guid>[^\]\s]+)\]")]
    private static partial Regex GuidPattern();

    [GeneratedRegex(@"^\d{6}$")]
    private static partial Regex CodePattern();
}
