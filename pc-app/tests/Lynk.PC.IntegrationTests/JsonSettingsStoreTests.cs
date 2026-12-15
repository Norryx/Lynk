using Lynk.PC.Core;
using Lynk.PC.Infrastructure;

namespace Lynk.PC.IntegrationTests;

public sealed class JsonSettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lynk-tests-" + Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(_dir, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public async Task First_load_creates_defaults_and_persists_a_stable_host_id()
    {
        var store = new JsonSettingsStore(SettingsPath);
        var first = await store.LoadAsync();
        var second = await new JsonSettingsStore(SettingsPath).LoadAsync();

        Assert.True(File.Exists(SettingsPath));
        Assert.False(string.IsNullOrWhiteSpace(first.HostId));
        Assert.Equal(first.HostId, second.HostId);
    }

    [Fact]
    public async Task Save_then_load_round_trips()
    {
        var store = new JsonSettingsStore(SettingsPath);
        await store.SaveAsync(new AppSettings { HostId = "abc", DisplayName = "Living Room" });

        var loaded = await new JsonSettingsStore(SettingsPath).LoadAsync();

        Assert.Equal("abc", loaded.HostId);
        Assert.Equal("Living Room", loaded.DisplayName);
    }

    [Fact]
    public async Task Second_save_keeps_previous_version_as_backup_and_leaves_no_temp_file()
    {
        var store = new JsonSettingsStore(SettingsPath);
        await store.SaveAsync(new AppSettings { HostId = "one" });
        await store.SaveAsync(new AppSettings { HostId = "two" });

        Assert.Contains("one", await File.ReadAllTextAsync(SettingsPath + ".bak"));
        Assert.Contains("two", await File.ReadAllTextAsync(SettingsPath));
        Assert.False(File.Exists(SettingsPath + ".tmp"));
    }

    [Fact]
    public async Task Torn_main_file_falls_back_to_backup()
    {
        var store = new JsonSettingsStore(SettingsPath);
        await store.SaveAsync(new AppSettings { HostId = "good" });
        await store.SaveAsync(new AppSettings { HostId = "newer" });
        await File.WriteAllTextAsync(SettingsPath, "{ \"HostId\": \"ne"); // simulated crash mid-write

        var loaded = await new JsonSettingsStore(SettingsPath).LoadAsync();

        Assert.Equal("good", loaded.HostId);
    }

    [Fact]
    public async Task Corrupt_main_and_no_backup_resets_to_defaults_and_keeps_the_bad_file()
    {
        Directory.CreateDirectory(_dir);
        await File.WriteAllTextAsync(SettingsPath, "not json at all");

        var loaded = await new JsonSettingsStore(SettingsPath).LoadAsync();

        Assert.False(string.IsNullOrWhiteSpace(loaded.HostId));
        Assert.Single(Directory.GetFiles(_dir, "settings.json.corrupt-*"));
        // A fresh, valid file replaced the corrupt one.
        var again = await new JsonSettingsStore(SettingsPath).LoadAsync();
        Assert.Equal(loaded.HostId, again.HostId);
    }
}
