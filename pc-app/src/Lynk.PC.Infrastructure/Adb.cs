using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;

namespace Lynk.PC.Infrastructure;

public sealed record AdbResult(int ExitCode, string Output);

public interface IAdbRunner
{
    /// <summary>Runs one adb command. A command that does not finish in time returns a non-zero exit code.</summary>
    Task<AdbResult> RunAsync(IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken ct = default);
}

/// <summary>
/// Finds Google's adb on this PC. Lynk does not ship it: the Android SDK licence does not allow
/// passing it on, so it is either already installed or downloaded from Google when the user asks.
/// </summary>
public static class AdbTool
{
    public const string LicenseAddress = "https://developer.android.com/studio/terms";
    public const string DownloadAddress = "https://dl.google.com/android/repository/platform-tools-latest-windows.zip";

    public static string? Find(string lynkRoot)
    {
        var folders = new List<string> { Path.Combine(lynkRoot, "platform-tools") };
        foreach (var variable in new[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
        {
            if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } sdk)
                folders.Add(Path.Combine(sdk, "platform-tools"));
        }
        folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Android", "Sdk", "platform-tools"));
        folders.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));

        return folders.Where(Path.IsPathFullyQualified)
            .Select(f => Path.Combine(f, "adb.exe"))
            .FirstOrDefault(File.Exists);
    }

    /// <summary>Downloads Google's platform tools into Lynk's own folder.</summary>
    public static async Task DownloadAsync(string lynkRoot, HttpClient http, CancellationToken ct = default)
    {
        Directory.CreateDirectory(lynkRoot);
        var zip = Path.Combine(lynkRoot, "platform-tools.zip");
        try
        {
            await using (var source = await http.GetStreamAsync(DownloadAddress, ct).ConfigureAwait(false))
            await using (var target = File.Create(zip))
            {
                await source.CopyToAsync(target, ct).ConfigureAwait(false);
            }
            // The archive has a single "platform-tools" folder at its top.
            ZipFile.ExtractToDirectory(zip, lynkRoot, overwriteFiles: true);
        }
        finally
        {
            File.Delete(zip);
        }
    }
}

public sealed class AdbProcessRunner(string adbPath) : IAdbRunner
{
    public async Task<AdbResult> RunAsync(IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken ct = default)
    {
        var info = new ProcessStartInfo(adbPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);

        try
        {
            using var process = Process.Start(info)!;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(timeout);
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);
            var error = process.StandardError.ReadToEndAsync(limit.Token);
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                return new AdbResult(process.ExitCode, await output.ConfigureAwait(false) + await error.ConfigureAwait(false));
            }
            catch (OperationCanceledException)
            {
                // Only the command started here. The adb server it may use belongs to whoever started it.
                try { process.Kill(); } catch (InvalidOperationException) { }
                ct.ThrowIfCancellationRequested();
                return new AdbResult(-1, "timeout");
            }
        }
        catch (Exception ex) when (ex is Win32Exception or IOException)
        {
            return new AdbResult(-1, ex.Message);
        }
    }
}
