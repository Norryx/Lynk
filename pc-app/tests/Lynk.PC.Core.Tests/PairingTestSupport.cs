using System.Security.Cryptography;
using Lynk.PC.Core;

namespace Lynk.PC.Core.Tests;

internal sealed class FakeTime : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

internal sealed class MemoryDeviceStore : IPairedDeviceStore
{
    private readonly List<PairedDevice> _devices = [];
    public IReadOnlyList<PairedDevice> List() => _devices.ToList();
    public void Add(PairedDevice device) => _devices.Add(device);
    public bool Remove(string deviceId) => _devices.RemoveAll(d => d.Id == deviceId) > 0;
    public bool Rename(string deviceId, string name)
    {
        var i = _devices.FindIndex(d => d.Id == deviceId);
        if (i < 0) return false;
        _devices[i] = _devices[i] with { Name = name };
        return true;
    }
    public PairedDevice? FindByCredentialHash(string credentialHash)
        => _devices.FirstOrDefault(d => d.CredentialHash == credentialHash);
}

/// <summary>Plays the TV side of the protocol against a PairingService.</summary>
internal sealed class FakeTv
{
    public byte[] TvNonce { get; } = RandomNumberGenerator.GetBytes(16);
    public byte[] ClaimSecret { get; } = RandomNumberGenerator.GetBytes(32);
    public string Commit => PairingCrypto.Sha256Hex(TvNonce);
    public string ClaimSecretHash => PairingCrypto.Sha256Hex(ClaimSecret);
    public string TvNonceHex => Convert.ToHexStringLower(TvNonce);
    public string ClaimSecretHex => Convert.ToHexStringLower(ClaimSecret);
}
