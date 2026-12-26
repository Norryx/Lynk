using Lynk.PC.Infrastructure;
using Xunit;

namespace Lynk.PC.IntegrationTests;

public sealed class TvInstallerTests : IDisposable
{
    private readonly string _apk = Path.GetTempFileName();

    private readonly string _phoneApk = Path.GetTempFileName();
    private AndroidApps Apps => new(_apk, _phoneApk);

    public void Dispose()
    {
        File.Delete(_apk);
        File.Delete(_phoneApk);
    }

    private sealed class FakeAdb : IAdbRunner
    {
        public List<string> Calls { get; } = [];
        public string Services { get; set; } = "";
        public Queue<string> States { get; } = new();
        public string Connect { get; set; } = "connected to 192.168.1.20:5555";
        public string Features { get; set; } = "feature:android.software.leanback";
        public AdbResult Install { get; set; } = new(0, "Performing Streamed Install\nSuccess");
        public string Pair { get; set; } = "Successfully paired to 192.168.1.20:40001";

        public Task<AdbResult> RunAsync(IReadOnlyList<string> a, TimeSpan timeout, CancellationToken ct = default)
        {
            var line = string.Join(' ', a);
            Calls.Add(line);
            AdbResult result = line switch
            {
                "mdns services" => new(0, Services),
                _ when a[0] == "pair" => new(0, Pair),
                _ when a[0] == "connect" => new(0, Connect),
                _ when line.EndsWith("get-state") => new(0, States.Count > 0 ? States.Dequeue() : "device"),
                _ when line.EndsWith("list features") => new(0, Features),
                _ when a.Count > 2 && a[2] == "install" => Install,
                _ => new(0, ""),
            };
            return Task.FromResult(result);
        }
    }

    private static TvInstaller Installer(FakeAdb adb) => new(adb, (_, _) => Task.CompletedTask) { ApprovalAttempts = 3 };

    [Fact]
    public async Task An_approved_tv_gets_the_app_and_it_is_started_then_disconnected()
    {
        var adb = new FakeAdb();

        var outcome = await Installer(adb).InstallAsync("192.168.1.20", null, Apps);

        Assert.Equal(TvInstallResult.Installed, outcome.Result);
        Assert.Contains($"-s 192.168.1.20:5555 install -r {_apk}", adb.Calls);
        Assert.Contains("-s 192.168.1.20:5555 shell am start -n com.lynk.tv/.MainActivity", adb.Calls);
        Assert.Equal("disconnect 192.168.1.20:5555", adb.Calls[^1]);
        Assert.DoesNotContain(adb.Calls, c => c.Contains("uninstall"));
    }

    [Fact]
    public async Task A_code_pairs_on_the_pairing_port_and_connects_on_the_announced_one()
    {
        var adb = new FakeAdb
        {
            Services = "adb-X\t_adb-tls-pairing._tcp\t192.168.1.20:40001\nadb-X\t_adb-tls-connect._tcp\t192.168.1.20:40002",
        };

        var outcome = await Installer(adb).InstallAsync("192.168.1.20", "123456", Apps);

        Assert.Equal(TvInstallResult.Installed, outcome.Result);
        Assert.Contains("pair 192.168.1.20:40001 123456", adb.Calls);
        Assert.Contains("connect 192.168.1.20:40002", adb.Calls);
    }

    [Fact]
    public async Task A_code_without_a_known_pairing_port_asks_for_it()
    {
        var outcome = await Installer(new FakeAdb()).InstallAsync("192.168.1.20", "123456", Apps);

        Assert.Equal(TvInstallResult.PairingPortNeeded, outcome.Result);
    }

    [Fact]
    public async Task The_user_gets_time_to_accept_on_the_tv()
    {
        var adb = new FakeAdb { Connect = "failed to authenticate to 192.168.1.20:5555" };
        adb.States.Enqueue("error: device unauthorized.");
        adb.States.Enqueue("device");

        var outcome = await Installer(adb).InstallAsync("192.168.1.20", null, Apps);

        Assert.Equal(TvInstallResult.Installed, outcome.Result);
    }

    [Fact]
    public async Task A_question_nobody_accepts_ends_without_installing()
    {
        var adb = new FakeAdb { Connect = "failed to authenticate to 192.168.1.20:5555" };
        for (var i = 0; i < 3; i++) adb.States.Enqueue("error: device unauthorized.");

        var outcome = await Installer(adb).InstallAsync("192.168.1.20", null, Apps);

        Assert.Equal(TvInstallResult.NotApproved, outcome.Result);
        Assert.DoesNotContain(adb.Calls, c => c.Contains(" install "));
    }

    [Fact]
    public async Task A_refused_connection_is_reported_at_once()
    {
        var adb = new FakeAdb { Connect = "cannot connect to 192.168.1.20:5555: refused" };
        adb.States.Enqueue("error: device not found");

        var outcome = await Installer(adb).InstallAsync("192.168.1.20", null, Apps);

        Assert.Equal(TvInstallResult.CannotConnect, outcome.Result);
    }

    [Fact]
    public async Task A_phone_gets_the_app_for_phones()
    {
        var adb = new FakeAdb { Features = "feature:android.hardware.touchscreen" };

        var outcome = await Installer(adb).InstallAsync("192.168.1.20", null, Apps);

        Assert.Equal(TvInstallResult.Installed, outcome.Result);
        Assert.Contains($"-s 192.168.1.20:5555 install -r {_phoneApk}", adb.Calls);
        Assert.Contains(adb.Calls, c => c.EndsWith("am start -n com.lynk.mobile/.MainActivity"));
    }

    [Theory]
    [InlineData("feature:android.hardware.touchscreen\nfeature:android.hardware.type.watch")]
    [InlineData("feature:android.hardware.type.automotive")]
    [InlineData("feature:android.hardware.wifi")]
    public async Task Another_kind_of_device_is_left_alone(string features)
    {
        var adb = new FakeAdb { Features = features };

        var outcome = await Installer(adb).InstallAsync("192.168.1.20", null, Apps);

        Assert.Equal(TvInstallResult.NotSupported, outcome.Result);
        Assert.DoesNotContain(adb.Calls, c => c.Contains(" install "));
    }

    [Theory]
    [InlineData("feature:android.software.leanback", TvInstallResult.NoTvApp)]
    [InlineData("feature:android.hardware.touchscreen", TvInstallResult.NoPhoneApp)]
    public async Task A_missing_app_is_named_by_the_device_that_needs_it(string features, TvInstallResult expected)
    {
        var adb = new FakeAdb { Features = features };

        var outcome = await Installer(adb).InstallAsync("192.168.1.20", null, new AndroidApps("no-tv.apk", "no-phone.apk"));

        Assert.Equal(expected, outcome.Result);
        Assert.DoesNotContain(adb.Calls, c => c.Contains(" install "));
    }

    [Theory]
    [InlineData("Failure [INSTALL_FAILED_UPDATE_INCOMPATIBLE: x]", TvInstallResult.DifferentSignature)]
    [InlineData("Failure [INSTALL_FAILED_VERSION_DOWNGRADE]", TvInstallResult.NewerAlreadyInstalled)]
    [InlineData("Failure [INSTALL_FAILED_INSUFFICIENT_STORAGE]", TvInstallResult.NoSpace)]
    [InlineData("Failure [SOMETHING_ELSE]", TvInstallResult.Failed)]
    public async Task A_failed_installation_is_named(string output, TvInstallResult expected)
    {
        var adb = new FakeAdb { Install = new(1, output) };

        var outcome = await Installer(adb).InstallAsync("192.168.1.20", null, Apps);

        Assert.Equal(expected, outcome.Result);
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("tv.local")]
    [InlineData("192.168.1")]
    [InlineData("192.168.1.20:99999")]
    [InlineData("-a")]
    public async Task Only_a_local_address_is_accepted(string address)
    {
        var adb = new FakeAdb();

        var outcome = await Installer(adb).InstallAsync(address, null, Apps);

        Assert.Equal(TvInstallResult.InvalidAddress, outcome.Result);
        Assert.Empty(adb.Calls);
    }

    [Fact]
    public async Task Announced_and_scanned_devices_are_listed_once()
    {
        var adb = new FakeAdb { Services = "adb-X\t_adb-tls-connect._tcp\t192.168.1.20:40002" };

        var found = await Installer(adb).FindAsync(
            _ => Task.FromResult<IReadOnlyList<string>>(["192.168.1.20", "192.168.1.30"]));

        Assert.Equal(
            [new TvCandidate("192.168.1.20", 40002, null), new TvCandidate("192.168.1.30", 5555, null)], found);
    }
}
