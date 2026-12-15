using System.Diagnostics;
using System.Security.Cryptography;
using System.ServiceProcess;
using Microsoft.Extensions.Logging;

namespace Lynk.PC.Infrastructure;

public sealed record SunshineStatus(bool Installed, string? Version, string? InstallDirectory, string? ServiceState);

/// <summary>Read-only detection of an existing Sunshine installation. It never modifies anything.</summary>
public static class SunshineDetector
{
    public static SunshineStatus Detect(IEnumerable<string>? searchRoots = null)
    {
        searchRoots ??=
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Sunshine"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Sunshine"),
        ];

        foreach (var dir in searchRoots)
        {
            var exe = Path.Combine(dir, "sunshine.exe");
            if (File.Exists(exe))
            {
                var version = FileVersionInfo.GetVersionInfo(exe).ProductVersion;
                return new SunshineStatus(true, version, dir, ServiceState());
            }
        }
        return new SunshineStatus(false, null, null, null);
    }

    private static string? ServiceState()
    {
        try
        {
            using var service = new ServiceController("SunshineService");
            return service.Status.ToString();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}

/// <summary>A pinned Sunshine release. The hash must come from a source the maintainer verified.</summary>
public sealed record SunshineRelease(string Version, Uri DownloadUrl, string Sha256Hex);

public enum InstallResult
{
    Installed,
    ConsentRequired,
    NoPinnedRelease,
    AlreadyInstalled,
    DownloadFailed,
    HashMismatch,
    InstallerFailed,
}

public interface IFileDownloader
{
    Task DownloadAsync(Uri url, string destinationPath, CancellationToken cancellationToken);
}

public interface IInstallerRunner
{
    /// <summary>Runs the installer elevated and returns its exit code.</summary>
    Task<int> RunElevatedAsync(string installerPath, CancellationToken cancellationToken);
}

/// <summary>
/// Consent-gated Sunshine install. It refuses without explicit consent, never replaces an
/// existing installation, verifies the SHA-256 of the pinned download, and only then asks the
/// runner to execute it elevated.
/// </summary>
public sealed class SunshineInstaller(
    SunshineRelease? release, IFileDownloader downloader, IInstallerRunner runner,
    Func<SunshineStatus> detect, ILogger<SunshineInstaller>? logger = null)
{
    public bool IsConfigured => release is not null;

    public async Task<InstallResult> InstallAsync(bool userConsented, CancellationToken cancellationToken = default)
    {
        if (!userConsented) return InstallResult.ConsentRequired;
        if (release is null) return InstallResult.NoPinnedRelease;
        if (detect().Installed) return InstallResult.AlreadyInstalled;

        var path = Path.Combine(Path.GetTempPath(), $"lynk-sunshine-{Guid.NewGuid():N}{Path.GetExtension(release.DownloadUrl.AbsolutePath)}");
        try
        {
            try
            {
                await downloader.DownloadAsync(release.DownloadUrl, path, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
            {
                logger?.LogWarning(ex, "Sunshine download failed");
                return InstallResult.DownloadFailed;
            }

            var actual = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false)));
            if (!string.Equals(actual, release.Sha256Hex, StringComparison.OrdinalIgnoreCase))
            {
                logger?.LogError("Sunshine download hash mismatch");
                return InstallResult.HashMismatch;
            }

            var exit = await runner.RunElevatedAsync(path, cancellationToken).ConfigureAwait(false);
            logger?.LogInformation("Sunshine installer exited with {Code}", exit);
            // 3010 is the Windows Installer code for "installed, restart needed".
            return exit is 0 or 3010 ? InstallResult.Installed : InstallResult.InstallerFailed;
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { }
        }
    }
}

public sealed class HttpFileDownloader(HttpClient http) : IFileDownloader
{
    public async Task DownloadAsync(Uri url, string destinationPath, CancellationToken cancellationToken)
    {
        if (url.Scheme != Uri.UriSchemeHttps) throw new HttpRequestException("Only HTTPS downloads are allowed.");
        await using var source = await http.GetStreamAsync(url, cancellationToken).ConfigureAwait(false);
        await using var target = File.Create(destinationPath);
        await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
    }
}

public sealed class ElevatedProcessRunner : IInstallerRunner
{
    /// <summary>An .msi is run through msiexec (passive: progress shown, no questions); anything else is run directly.</summary>
    public static ProcessStartInfo BuildStartInfo(string installerPath)
    {
        var isMsi = string.Equals(Path.GetExtension(installerPath), ".msi", StringComparison.OrdinalIgnoreCase);
        return isMsi
            ? new ProcessStartInfo("msiexec.exe", $"/i \"{installerPath}\" /passive /norestart") { UseShellExecute = true, Verb = "runas" }
            : new ProcessStartInfo(installerPath) { UseShellExecute = true, Verb = "runas" };
    }

    public async Task<int> RunElevatedAsync(string installerPath, CancellationToken cancellationToken)
    {
        // The shell shows the UAC prompt; the app itself never runs elevated.
        using var process = Process.Start(BuildStartInfo(installerPath))
                            ?? throw new InvalidOperationException("Installer did not start.");
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return process.ExitCode;
    }
}
