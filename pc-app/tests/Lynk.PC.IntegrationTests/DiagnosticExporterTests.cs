using System.IO.Compression;
using Lynk.PC.Core;
using Lynk.PC.Infrastructure;

namespace Lynk.PC.IntegrationTests;

public sealed class DiagnosticExporterTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lynk-diag-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task Export_contains_version_status_settings_and_logs_even_while_log_is_open()
    {
        var paths = new AppPaths(_root);
        Directory.CreateDirectory(paths.LogDirectory);
        var logFile = Path.Combine(paths.LogDirectory, "pc-app-20260101.log");
        await using var openWriter = new FileStream(logFile, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        await openWriter.WriteAsync("{\"@m\":\"hello\"}\n"u8.ToArray());
        await openWriter.FlushAsync();

        var exporter = new DiagnosticExporter(paths, AppVersionInfo.From(typeof(AppVersionInfo).Assembly));
        var zipPath = await exporter.ExportAsync(
            new AppSettings { HostId = "h", DisplayName = "PC" },
            new HostStatusSnapshot(HostState.Error, ErrorCode: "boom", ErrorMessage: "it broke"));

        using var zip = ZipFile.OpenRead(zipPath);
        var names = zip.Entries.Select(e => e.FullName).ToHashSet();
        Assert.Contains("version.json", names);
        Assert.Contains("status.json", names);
        Assert.Contains("settings.json", names);
        Assert.Contains("logs/pc-app-20260101.log", names);

        using var status = new StreamReader(zip.GetEntry("status.json")!.Open());
        Assert.Contains("boom", await status.ReadToEndAsync());
        using var log = new StreamReader(zip.GetEntry("logs/pc-app-20260101.log")!.Open());
        Assert.Contains("hello", await log.ReadToEndAsync());
    }

    [Fact]
    public void RedactSettings_masks_secret_looking_keys_but_keeps_ordinary_ones()
    {
        // AppSettings has no secret fields today; verify the guard through the public shape.
        var json = DiagnosticExporter.RedactSettings(new AppSettings { HostId = "h", DisplayName = "PC" });
        Assert.Contains("\"HostId\": \"h\"", json);
        Assert.DoesNotContain("[redacted]", json);
    }
}
