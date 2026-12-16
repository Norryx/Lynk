using System.Diagnostics;
using System.Security.Cryptography;
using System.ServiceProcess;
using Microsoft.Extensions.Logging;

namespace Lynk.PC.Infrastructure;

/// <summary>A pinned release of the virtual controller driver the streaming host needs.</summary>
public sealed record GamepadDriverRelease(string Version, Uri DownloadUrl, string Sha256Hex);

/// <summary>Read-only check for the driver. Any installed version counts: Lynk never replaces one.</summary>
public static class GamepadDriverDetector
{
    public static bool IsInstalled()
    {
        try
        {
            using var service = new ServiceController("ViGEmBus");
            _ = service.Status;
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}

/// <summary>
/// Downloads and installs the driver. Meant to run inside the already elevated setup step, so the
/// file is held open (no writes, no delete) from the hash check until the installer has exited:
/// the temporary folder is writable by the user's non-elevated programs.
/// </summary>
public sealed class GamepadDriverInstaller(
    GamepadDriverRelease release, IFileDownloader downloader, IInstallerRunner runner,
    Func<bool> isInstalled, ILogger<GamepadDriverInstaller>? logger = null)
{
    /// <summary>True when the driver is present afterwards, or already was.</summary>
    public async Task<bool> EnsureInstalledAsync(CancellationToken cancellationToken = default)
    {
        if (isInstalled()) return true;

        var path = Path.Combine(Path.GetTempPath(), $"lynk-gamepad-{Guid.NewGuid():N}.exe");
        try
        {
            await downloader.DownloadAsync(release.DownloadUrl, path, cancellationToken).ConfigureAwait(false);

            await using var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(locked, cancellationToken).ConfigureAwait(false));
            if (!string.Equals(actual, release.Sha256Hex, StringComparison.OrdinalIgnoreCase))
            {
                logger?.LogError("Controller driver download hash mismatch");
                return false;
            }

            var exit = await runner.RunElevatedAsync(path, cancellationToken).ConfigureAwait(false);
            logger?.LogInformation("Controller driver installer exited with {Code}", exit);
            return exit is 0 or 3010;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or System.ComponentModel.Win32Exception)
        {
            logger?.LogWarning(ex, "Controller driver install failed");
            return false;
        }
        finally
        {
            try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}

/// <summary>Runs the driver's installer with progress shown, no questions and no automatic restart.</summary>
public sealed class GamepadDriverRunner : IInstallerRunner
{
    public const string Arguments = "/passive /norestart";

    public async Task<int> RunElevatedAsync(string installerPath, CancellationToken cancellationToken)
    {
        using var process = Process.Start(new ProcessStartInfo(installerPath, Arguments) { UseShellExecute = true, Verb = "runas" })
                            ?? throw new InvalidOperationException("Installer did not start.");
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return process.ExitCode;
    }
}
