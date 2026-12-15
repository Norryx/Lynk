using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging;

namespace Lynk.PC.Infrastructure;

/// <summary>
/// The host identity: a long-lived self-signed ECDSA P-256 certificate. It is persisted as a PFX
/// protected with DPAPI (current user), so the private key never sits on disk in the clear.
/// The SHA-256 fingerprint of the certificate is the identity TVs pin.
/// </summary>
public sealed class IdentityCertificateStore
{
    private readonly string _path;
    private readonly ILogger<IdentityCertificateStore>? _logger;

    public IdentityCertificateStore(string path, ILogger<IdentityCertificateStore>? logger = null)
    {
        _path = path;
        _logger = logger;
    }

    public X509Certificate2 LoadOrCreate()
    {
        if (File.Exists(_path))
        {
            try
            {
                var pfx = ProtectedData.Unprotect(File.ReadAllBytes(_path), null, DataProtectionScope.CurrentUser);
                return Load(pfx);
            }
            catch (Exception ex) when (ex is CryptographicException or IOException)
            {
                // A new certificate means TVs must pair again, which is the safe failure mode.
                _logger?.LogError(ex, "Identity certificate could not be loaded; generating a new one");
            }
        }

        using var created = CreateSelfSigned();
        var bytes = created.Export(X509ContentType.Pfx);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllBytes(temp, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
        File.Move(temp, _path, overwrite: true);
        _logger?.LogInformation("Created a new host identity certificate");
        // Round-trip through PFX: an ephemeral key from CreateSelfSigned cannot be used by SChannel for TLS servers.
        return Load(bytes);
    }

    public static byte[] Fingerprint(X509Certificate2 certificate) => SHA256.HashData(certificate.RawData);

    private static X509Certificate2 Load(byte[] pfx)
        => X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);

    private static X509Certificate2 CreateSelfSigned()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Lynk Host", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid("1.3.6.1.5.5.7.3.1")], false)); // server authentication
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
    }
}
