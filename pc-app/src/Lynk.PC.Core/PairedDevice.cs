namespace Lynk.PC.Core;

/// <summary>A TV that completed pairing. Only a hash of its credential is stored.</summary>
public sealed record PairedDevice(string Id, string Name, string CredentialHash, DateTimeOffset PairedAt);

public interface IPairedDeviceStore
{
    IReadOnlyList<PairedDevice> List();
    void Add(PairedDevice device);
    bool Remove(string deviceId);
    PairedDevice? FindByCredentialHash(string credentialHash);
}
