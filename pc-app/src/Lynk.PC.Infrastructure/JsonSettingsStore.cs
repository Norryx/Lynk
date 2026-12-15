using System.Text.Json;
using Lynk.PC.Core;
using Microsoft.Extensions.Logging;

namespace Lynk.PC.Infrastructure;

/// <summary>
/// Settings persisted as JSON with crash-safe writes: the new content is written and flushed to a
/// temp file, then swapped in with <see cref="File.Replace(string,string,string?)"/> so the previous
/// version stays available as <c>.bak</c>. A torn or corrupt main file falls back to the backup.
/// </summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _path;
    private readonly ILogger<JsonSettingsStore>? _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public JsonSettingsStore(string path, ILogger<JsonSettingsStore>? logger = null)
    {
        _path = path;
        _logger = logger;
    }

    private string BackupPath => _path + ".bak";
    private string TempPath => _path + ".tmp";

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var fromMain = await TryReadAsync(_path, cancellationToken).ConfigureAwait(false);
            if (fromMain is not null)
            {
                return fromMain;
            }

            var fromBackup = await TryReadAsync(BackupPath, cancellationToken).ConfigureAwait(false);
            if (fromBackup is not null)
            {
                _logger?.LogWarning("Settings file was missing or unreadable; restored from backup");
                return fromBackup;
            }

            if (File.Exists(_path))
            {
                QuarantineCorruptFile();
            }

            var defaults = new AppSettings();
            await WriteAsync(defaults, cancellationToken).ConfigureAwait(false);
            _logger?.LogInformation("Created default settings");
            return defaults;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await WriteAsync(settings, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task WriteAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

        await using (var stream = new FileStream(TempPath, FileMode.Create, FileAccess.Write, FileShare.None,
                         4096, FileOptions.WriteThrough))
        {
            await JsonSerializer.SerializeAsync(stream, settings, JsonOptions, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            stream.Flush(flushToDisk: true);
        }

        if (File.Exists(_path))
        {
            File.Replace(TempPath, _path, BackupPath, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(TempPath, _path);
        }
    }

    private async Task<AppSettings?> TryReadAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var settings = await JsonSerializer.DeserializeAsync<AppSettings>(stream, JsonOptions, cancellationToken)
                .ConfigureAwait(false);
            if (settings is null || string.IsNullOrWhiteSpace(settings.HostId))
            {
                return null;
            }
            return settings;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _logger?.LogWarning(ex, "Could not read settings file {Path}", path);
            return null;
        }
    }

    private void QuarantineCorruptFile()
    {
        try
        {
            var target = $"{_path}.corrupt-{DateTime.UtcNow:yyyyMMddHHmmss}";
            File.Move(_path, target, overwrite: true);
            _logger?.LogWarning("Moved corrupt settings file to {Target}", target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger?.LogError(ex, "Could not quarantine corrupt settings file");
        }
    }
}
