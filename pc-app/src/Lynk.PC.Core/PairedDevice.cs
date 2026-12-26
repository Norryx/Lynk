namespace Lynk.PC.Core;

/// <summary>What kind of device paired. Sent by the device and used only to describe it on this PC.</summary>
public static class DeviceTypes
{
    public const string Tv = "tv";
    public const string Phone = "phone";
    public const string Tablet = "tablet";
    public const string Other = "other";

    /// <summary>A device that says nothing is a TV: the only client before the type existed.</summary>
    public static string Normalize(string? type) => type switch
    {
        null or "" or Tv => Tv,
        Phone or Tablet => type,
        _ => Other,
    };
}

/// <summary>A device that completed pairing. Only a hash of its credential is stored.</summary>
public sealed record PairedDevice(string Id, string Name, string CredentialHash, DateTimeOffset PairedAt,
    string Type = DeviceTypes.Tv);

public interface IPairedDeviceStore
{
    IReadOnlyList<PairedDevice> List();
    void Add(PairedDevice device);
    bool Remove(string deviceId);
    /// <summary>Changes only the name shown on this PC. False if there is no such device.</summary>
    bool Rename(string deviceId, string name);
    PairedDevice? FindByCredentialHash(string credentialHash);
}
