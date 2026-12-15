using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Lynk.PC.Core;

/// <summary>Primitives of the pairing protocol defined in host-api.openapi.yaml.</summary>
public static class PairingCrypto
{
    private static readonly byte[] Label = Encoding.ASCII.GetBytes("lynk-pairing-v1");

    public const int NonceBytes = 16;
    public const int CredentialBytes = 32;

    public static string Sha256Hex(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));

    /// <summary>6-digit comparison code. Both sides compute it; it is never sent over the network.</summary>
    public static string ComputeCode(ReadOnlySpan<byte> certFingerprint, ReadOnlySpan<byte> pcNonce, ReadOnlySpan<byte> tvNonce)
    {
        if (certFingerprint.Length != 32) throw new ArgumentException("Fingerprint must be 32 bytes", nameof(certFingerprint));
        if (pcNonce.Length != NonceBytes) throw new ArgumentException("pcNonce must be 16 bytes", nameof(pcNonce));
        if (tvNonce.Length != NonceBytes) throw new ArgumentException("tvNonce must be 16 bytes", nameof(tvNonce));

        Span<byte> input = stackalloc byte[Label.Length + 1 + 32 + NonceBytes + NonceBytes];
        Label.CopyTo(input);
        var o = Label.Length;
        input[o++] = 0;
        certFingerprint.CopyTo(input[o..]); o += 32;
        pcNonce.CopyTo(input[o..]); o += NonceBytes;
        tvNonce.CopyTo(input[o..]);

        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(input, hash);
        var value = BinaryPrimitives.ReadUInt32BigEndian(hash) % 1_000_000u;
        return value.ToString("D6");
    }

    public static bool TryParseHex(string? value, int expectedBytes, out byte[] bytes)
    {
        bytes = [];
        if (value is null || value.Length != expectedBytes * 2) return false;
        foreach (var c in value)
        {
            if (!(c is >= '0' and <= '9' or >= 'a' and <= 'f')) return false;
        }
        bytes = Convert.FromHexString(value);
        return true;
    }

    public static bool HashesEqual(string aHex, string bHex)
        => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(aHex), Encoding.ASCII.GetBytes(bHex));
}
