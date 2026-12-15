using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lynk.PC.Core;

namespace Lynk.PC.Infrastructure;

/// <summary>
/// Builds a support bundle zip: version info, host status, redacted settings and recent logs.
/// Secrets are never written to settings today; the redaction list is a guard for future fields.
/// </summary>
public sealed class DiagnosticExporter
{
    private static readonly string[] SecretKeyFragments = ["secret", "token", "password", "credential", "key"];
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly AppPaths _paths;
    private readonly AppVersionInfo _version;
    private readonly Func<DateTimeOffset> _clock;

    public DiagnosticExporter(AppPaths paths, AppVersionInfo version, Func<DateTimeOffset>? clock = null)
    {
        _paths = paths;
        _version = version;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>Writes the bundle into <paramref name="outputDirectory"/> (default: the diagnostics folder) and returns its path.</summary>
    public async Task<string> ExportAsync(AppSettings settings, HostStatusSnapshot status,
        string? outputDirectory = null, CancellationToken cancellationToken = default)
    {
        var dir = outputDirectory ?? _paths.DiagnosticsDirectory;
        Directory.CreateDirectory(dir);
        var now = _clock();
        var zipPath = Path.Combine(dir, $"lynk-pc-diagnostics-{now:yyyyMMdd-HHmmss}.zip");

        await using (var fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            WriteJson(zip, "version.json", new
            {
                _version.Version,
                _version.InformationalVersion,
                _version.ApiVersion,
                ExportedAtUtc = now.UtcDateTime,
                Os = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
                Runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
                Architecture = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString(),
            });
            WriteJson(zip, "status.json", new
            {
                State = status.State.ToString(),
                status.ActiveSessionId,
                status.ErrorCode,
                status.ErrorMessage,
            });
            WriteRaw(zip, "settings.json", RedactSettings(settings));

            if (Directory.Exists(_paths.LogDirectory))
            {
                foreach (var log in new DirectoryInfo(_paths.LogDirectory).EnumerateFiles("*.log")
                             .OrderByDescending(f => f.LastWriteTimeUtc).Take(7))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var entry = zip.CreateEntry($"logs/{log.Name}", CompressionLevel.Optimal);
                    await using var entryStream = entry.Open();
                    await using var source = new FileStream(log.FullName, FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete);
                    await source.CopyToAsync(entryStream, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        return zipPath;
    }

    internal static string RedactSettings(AppSettings settings)
    {
        var node = JsonSerializer.SerializeToNode(settings, JsonOptions) as JsonObject ?? new JsonObject();
        foreach (var key in node.Select(p => p.Key).ToList())
        {
            if (SecretKeyFragments.Any(f => key.Contains(f, StringComparison.OrdinalIgnoreCase)))
            {
                node[key] = "[redacted]";
            }
        }
        return node.ToJsonString(JsonOptions);
    }

    private static void WriteJson(ZipArchive zip, string name, object value)
        => WriteRaw(zip, name, JsonSerializer.Serialize(value, JsonOptions));

    private static void WriteRaw(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new System.Text.UTF8Encoding(false));
        writer.Write(content);
    }
}
