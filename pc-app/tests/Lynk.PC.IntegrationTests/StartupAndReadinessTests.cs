using Lynk.PC.Infrastructure;

namespace Lynk.PC.IntegrationTests;

public sealed class StartupAndReadinessTests
{
    private sealed class FakeRunKey : IRunKey
    {
        public Dictionary<string, string> Values { get; } = [];
        public string? Read(string name) => Values.GetValueOrDefault(name);
        public void Write(string name, string value) => Values[name] = value;
        public void Delete(string name) => Values.Remove(name);
    }

    [Fact]
    public void Startup_is_off_until_turned_on_and_starts_in_the_tray()
    {
        var key = new FakeRunKey();
        var startup = new StartupRegistration(key, @"C:\Program Files\Lynk\Lynk.exe");
        Assert.False(startup.IsEnabled);

        startup.Set(true);
        Assert.True(startup.IsEnabled);
        Assert.Equal("\"C:\\Program Files\\Lynk\\Lynk.exe\" --background", key.Values["Lynk"]);

        startup.Set(false);
        Assert.False(startup.IsEnabled);
        Assert.Empty(key.Values);
    }

    [Fact]
    public void An_entry_for_another_copy_counts_as_off_and_is_repaired()
    {
        var key = new FakeRunKey();
        key.Values["Lynk"] = "\"D:\\old\\Lynk.exe\" --background";
        var startup = new StartupRegistration(key, @"C:\new\Lynk.exe");
        Assert.False(startup.IsEnabled);

        startup.Set(true);
        Assert.True(startup.IsEnabled);
    }

    private static CompatibilityCheck? Check(string id, bool? driver = null, WakeFacts? wake = null) =>
        CompatibilityReport.Evaluate(new SystemFacts(26100, ["NVIDIA"], ["192.168.1.2"],
            new SunshineStatus(true, "1", null, null), driver, wake)).SingleOrDefault(c => c.Id == id);

    [Fact]
    public void A_missing_gamepad_driver_is_a_warning()
    {
        Assert.Null(Check("controller"));
        Assert.Equal(CheckStatus.Ok, Check("controller", driver: true)!.Status);
        Assert.Equal(CheckStatus.Warning, Check("controller", driver: false)!.Status);
    }

    [Theory]
    [InlineData(null, true, CheckStatus.Warning)]
    [InlineData("AA:BB:CC:DD:EE:FF", false, CheckStatus.Warning)]
    [InlineData("AA:BB:CC:DD:EE:FF", true, CheckStatus.Ok)]
    public void Waking_needs_an_adapter_and_starting_with_windows(string? mac, bool starts, CheckStatus expected)
        => Assert.Equal(expected, Check("wake", wake: new WakeFacts(mac, starts))!.Status);
}

public sealed class StreamingNowTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("lynk-log").FullName;

    private bool Active(string log)
    {
        Directory.CreateDirectory(Path.Combine(_directory, "config"));
        File.WriteAllText(Path.Combine(_directory, "config", "sunshine.log"), log);
        return new StreamConnections(() => _directory).Active();
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void A_stream_is_active_until_every_client_has_left()
    {
        const string connected = "[t]: Info: CLIENT CONNECTED\n";
        const string left = "[t]: Info: CLIENT DISCONNECTED\n";
        Assert.False(Active(""));
        Assert.True(Active(connected));
        Assert.False(Active(connected + left));
        Assert.True(Active(connected + connected + left));
        // Seen on a real host: a session that ended without a "disconnected" line.
        const string session = "[t]: Info: New streaming session started [active sessions: 1]\n";
        Assert.False(Active(session + connected + session + connected + left));
        Assert.True(Active(session + connected + session + connected));
        Assert.False(new StreamConnections(() => null).Active());
    }
}
