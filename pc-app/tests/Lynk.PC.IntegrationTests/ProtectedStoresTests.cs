using Lynk.PC.Core;
using Lynk.PC.Infrastructure;

namespace Lynk.PC.IntegrationTests;

public sealed class ProtectedStoresTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lynk-store-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    [Fact]
    public void Identity_certificate_is_stable_across_loads_and_not_stored_in_clear()
    {
        var path = Path.Combine(_dir, "id.pfx.dpapi");
        using var first = new IdentityCertificateStore(path).LoadOrCreate();
        using var second = new IdentityCertificateStore(path).LoadOrCreate();

        Assert.Equal(IdentityCertificateStore.Fingerprint(first), IdentityCertificateStore.Fingerprint(second));
        Assert.True(second.HasPrivateKey);
        Assert.DoesNotContain("Lynk Host", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(path)));
    }

    [Fact]
    public void Corrupt_identity_file_is_replaced_by_a_new_certificate()
    {
        var path = Path.Combine(_dir, "id.pfx.dpapi");
        Directory.CreateDirectory(_dir);
        File.WriteAllBytes(path, [1, 2, 3, 4]);

        using var cert = new IdentityCertificateStore(path).LoadOrCreate();

        Assert.True(cert.HasPrivateKey);
    }

    [Fact]
    public void A_device_stored_before_types_existed_is_a_tv()
    {
        var path = Path.Combine(_dir, "devices-old.dpapi");
        Directory.CreateDirectory(_dir);
        var json = $$"""[{"Id":"d1","Name":"Smart TV Pro","CredentialHash":"{{new string('b', 64)}}","PairedAt":"2026-12-16T10:00:00+00:00"}]""";
        File.WriteAllBytes(path, System.Security.Cryptography.ProtectedData.Protect(System.Text.Encoding.UTF8.GetBytes(json),
            null, System.Security.Cryptography.DataProtectionScope.CurrentUser));

        Assert.Equal(DeviceTypes.Tv, Assert.Single(new ProtectedDeviceStore(path).List()).Type);
    }

    [Fact]
    public void Renaming_a_device_keeps_its_credential_and_survives_a_restart()
    {
        var path = Path.Combine(_dir, "devices-rename.dpapi");
        var store = new ProtectedDeviceStore(path);
        var raised = 0;
        store.Changed += (_, _) => raised++;
        store.Add(new PairedDevice("d1", "Smart TV Pro", new string('b', 64), DateTimeOffset.UtcNow));

        Assert.True(store.Rename("d1", "Living room"));
        Assert.False(store.Rename("missing", "x"));
        Assert.Equal(2, raised);

        var reloaded = new ProtectedDeviceStore(path);
        Assert.Equal("Living room", Assert.Single(reloaded.List()).Name);
        Assert.NotNull(reloaded.FindByCredentialHash(new string('b', 64)));
    }

    [Fact]
    public void Device_store_persists_hashes_and_supports_revocation()
    {
        var path = Path.Combine(_dir, "devices.dpapi");
        var store = new ProtectedDeviceStore(path);
        store.Add(new PairedDevice("d1", "Bed TV", new string('a', 64), DateTimeOffset.UtcNow));

        var reloaded = new ProtectedDeviceStore(path);
        Assert.Equal("Bed TV", Assert.Single(reloaded.List()).Name);
        Assert.NotNull(reloaded.FindByCredentialHash(new string('a', 64)));
        Assert.DoesNotContain("Bed TV", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(path)));

        Assert.True(reloaded.Remove("d1"));
        Assert.Empty(new ProtectedDeviceStore(path).List());
        Assert.False(reloaded.Remove("d1"));
    }

    [Fact]
    public void Unreadable_device_file_fails_closed_to_an_empty_list()
    {
        var path = Path.Combine(_dir, "devices.dpapi");
        Directory.CreateDirectory(_dir);
        File.WriteAllBytes(path, [9, 9, 9]);

        Assert.Empty(new ProtectedDeviceStore(path).List());
    }
}
