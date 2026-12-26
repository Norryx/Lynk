using System.Security.Cryptography;
using System.Text.Json;
using Lynk.PC.Core;
using Microsoft.Extensions.Logging;

namespace Lynk.PC.Infrastructure;

/// <summary>
/// Paired devices (name and credential hash, never the credential) in a DPAPI-protected file,
/// written atomically. Tech-stack.md proposes SQLite for structured data; a single small list
/// does not justify it yet, so this is the Phase 2 store behind <see cref="IPairedDeviceStore"/>.
/// </summary>
public sealed class ProtectedDeviceStore : IPairedDeviceStore
{
    private readonly string _path;
    private readonly ILogger<ProtectedDeviceStore>? _logger;
    private readonly object _gate = new();
    private List<PairedDevice> _devices;

    public ProtectedDeviceStore(string path, ILogger<ProtectedDeviceStore>? logger = null)
    {
        _path = path;
        _logger = logger;
        _devices = Read();
    }

    public event EventHandler? Changed;

    public IReadOnlyList<PairedDevice> List()
    {
        lock (_gate) { return _devices.ToList(); }
    }

    public void Add(PairedDevice device)
    {
        lock (_gate)
        {
            _devices.Add(device);
            Write();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public bool Remove(string deviceId)
    {
        bool removed;
        lock (_gate)
        {
            removed = _devices.RemoveAll(d => d.Id == deviceId) > 0;
            if (removed) Write();
        }
        if (removed) Changed?.Invoke(this, EventArgs.Empty);
        return removed;
    }

    public bool Rename(string deviceId, string name)
    {
        lock (_gate)
        {
            var index = _devices.FindIndex(d => d.Id == deviceId);
            if (index < 0) return false;
            _devices[index] = _devices[index] with { Name = name };
            Write();
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public PairedDevice? FindByCredentialHash(string credentialHash)
    {
        lock (_gate)
        {
            return _devices.FirstOrDefault(d => PairingCrypto.HashesEqual(d.CredentialHash, credentialHash));
        }
    }

    private List<PairedDevice> Read()
    {
        if (!File.Exists(_path)) return [];
        try
        {
            var json = ProtectedData.Unprotect(File.ReadAllBytes(_path), null, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<List<PairedDevice>>(json) ?? [];
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or IOException)
        {
            // Fail closed: an unreadable list means nobody is paired, never that everybody is.
            _logger?.LogError(ex, "Paired device list could not be read; starting with no paired devices");
            return [];
        }
    }

    private void Write()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        var protectedBytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(_devices), null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(temp, protectedBytes);
        if (File.Exists(_path)) File.Replace(temp, _path, _path + ".bak", ignoreMetadataErrors: true);
        else File.Move(temp, _path);
    }
}
