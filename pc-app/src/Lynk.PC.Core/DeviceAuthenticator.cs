namespace Lynk.PC.Core;

/// <summary>Resolves a bearer credential to a paired device; unknown or revoked credentials yield null.</summary>
public sealed class DeviceAuthenticator(IPairedDeviceStore store)
{
    public PairedDevice? Authenticate(string? bearerCredential)
    {
        if (!PairingCrypto.TryParseHex(bearerCredential, PairingCrypto.CredentialBytes, out var bytes))
        {
            return null;
        }
        return store.FindByCredentialHash(PairingCrypto.Sha256Hex(bytes));
    }
}
