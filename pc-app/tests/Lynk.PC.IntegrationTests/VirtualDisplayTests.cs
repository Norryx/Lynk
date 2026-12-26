using Lynk.PC.Core;
using Lynk.PC.Infrastructure;

namespace Lynk.PC.IntegrationTests;

public sealed class VirtualDisplayTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lynk-vdd").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private const string Log = """
        [2026-12-17 07:58:11.450]: Info: Currently available display devices:
        [
          {
            "device_id": "{real}",
            "edid": { "manufacturer_id": "PHL" }
          },
          {
            "device_id": "{virtual}",
            "edid": { "manufacturer_id": "MTT" },
            "info": null
          }
        ]
        [2026-12-17 07:58:12.000]: Info: next
        """;

    [Fact]
    public void Finds_the_virtual_screen_in_the_host_log()
    {
        Assert.Equal("{virtual}", VirtualDisplay.FindDeviceId(Log));
        Assert.Equal("{virtual}", VirtualDisplay.FindDeviceId(Log.ReplaceLineEndings("\r\n")));
        Assert.Null(VirtualDisplay.FindDeviceId(Log.Replace("MTT", "DEL")));
        Assert.Null(VirtualDisplay.FindDeviceId(Log[..150]));
    }

    [Fact]
    public void Settings_offer_every_rate_of_the_tv()
    {
        const string shipped = "<vdd_settings><global><g_refresh_rate>240</g_refresh_rate></global><resolutions/><cursor>kept</cursor></vdd_settings>";
        var xml = System.Xml.Linq.XDocument.Parse(VirtualDisplay.SettingsXml(shipped));
        Assert.Equal("kept", xml.Root!.Element("cursor")!.Value);
        Assert.Equal(["30", "60", "90", "100", "120"], xml.Descendants("g_refresh_rate").Select(e => e.Value));
        Assert.Equal(["1080", "1440", "2160"], xml.Descendants("height").Select(e => e.Value));
    }

    private const string Settings = "<vdd_settings><resolutions><resolution><width>1920</width><height>1080</height><refresh_rate>60</refresh_rate></resolution></resolutions><cursor>kept</cursor></vdd_settings>";
    private static readonly ScreenSize Phone = new(2400, 1080);

    private VirtualDisplayInstaller Installed(Func<bool> restart) =>
        new(new("1", new Uri("https://example.invalid/driver.zip"), new string('0', 64)), new WritingDownloader(), () => true,
            _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _dir, restartDevice: restart);

    [Fact]
    public async Task The_size_of_a_phone_is_added_once_and_the_screen_restarted()
    {
        var file = Path.Combine(_dir, "vdd_settings.xml");
        File.WriteAllText(file, Settings);
        var restarts = 0;
        var installer = Installed(() => { restarts++; return true; });

        Assert.False(VirtualDisplay.Offers(Phone, _dir));
        Assert.True(await installer.EnsureInstalledAsync([Phone]));
        Assert.True(await installer.EnsureInstalledAsync([Phone]));

        Assert.Equal(1, restarts);
        Assert.True(VirtualDisplay.Offers(Phone, _dir));
        Assert.True(VirtualDisplay.Offers(new ScreenSize(1920, 1080), _dir));
        Assert.Contains("<cursor>kept</cursor>", File.ReadAllText(file));
    }

    [Fact]
    public async Task Settings_go_back_when_the_screen_does_not_restart()
    {
        var file = Path.Combine(_dir, "vdd_settings.xml");
        File.WriteAllText(file, Settings);

        Assert.False(await Installed(() => false).EnsureInstalledAsync([Phone]));

        Assert.Equal(Settings, File.ReadAllText(file));
    }

    [Fact]
    public async Task A_driver_lynk_did_not_install_is_not_changed()
    {
        Assert.False(await Installed(() => throw new InvalidOperationException()).EnsureInstalledAsync([Phone]));
        Assert.True(await Installed(() => throw new InvalidOperationException()).EnsureInstalledAsync([]));
    }

    [Theory]
    [InlineData(ElevatedSetupOutcome.Done, true)]
    [InlineData(ElevatedSetupOutcome.Cancelled, false)]
    [InlineData(ElevatedSetupOutcome.VirtualDisplayFailed, false)]
    public async Task The_size_is_remembered_only_when_the_setup_went_through(ElevatedSetupOutcome outcome, bool kept)
    {
        var paths = new AppPaths(_dir);
        var host = new StreamingHost(paths, () => throw new InvalidOperationException());

        await host.AddScreenSizeAsync(Phone, () =>
        {
            Assert.Equal(["2400x1080"], new StreamingStateStore(paths.StreamingStateFile).Load().ScreenSizes);
            return Task.FromResult(outcome);
        });

        var state = new StreamingStateStore(paths.StreamingStateFile).Load();
        Assert.Equal(kept, state.VirtualDisplay);
        Assert.Equal(kept, state.ScreenSizes is ["2400x1080"]);
    }

    [Fact]
    public async Task A_download_with_the_wrong_hash_is_not_installed()
    {
        var created = false;
        var installer = new VirtualDisplayInstaller(new("1", new Uri("https://example.invalid/driver.zip"), new string('0', 64)),
            new WritingDownloader(), () => false, _ => created = true, _ => created = true, _dir);

        Assert.False(await installer.EnsureInstalledAsync([]));
        Assert.False(created);
    }

    [Fact]
    public async Task The_screen_choice_is_written_and_taken_back()
    {
        var config = Directory.CreateDirectory(Path.Combine(_dir, "config")).FullName;
        var conf = Path.Combine(config, "sunshine.conf");
        File.WriteAllText(conf, "dd_configuration_option = ensure_active\n");
        var configurator = new SunshineConfigurator(_dir, (_, _, _) => Task.FromResult(0), _ => Task.FromResult(true));

        await configurator.ApplyScreenAsync("{virtual}", turnOffMonitor: true, previousId: null);
        var text = File.ReadAllText(conf);
        Assert.Equal("{virtual}", SunshineConfFile.GetOption(text, "output_name"));
        Assert.Equal("ensure_only_display", SunshineConfFile.GetOption(text, "dd_configuration_option"));

        await configurator.ApplyScreenAsync(null, turnOffMonitor: false, previousId: "{virtual}");
        Assert.Null(SunshineConfFile.GetOption(File.ReadAllText(conf), "output_name"));
    }

    [Fact]
    public async Task A_screen_the_user_chose_is_left_alone()
    {
        var config = Directory.CreateDirectory(Path.Combine(_dir, "config")).FullName;
        var conf = Path.Combine(config, "sunshine.conf");
        File.WriteAllText(conf, "output_name = {mine}\n");
        var configurator = new SunshineConfigurator(_dir, (_, _, _) => Task.FromResult(0), _ => Task.FromResult(true));

        await configurator.ApplyScreenAsync(null, turnOffMonitor: false, previousId: "{virtual}");

        Assert.Equal("{mine}", SunshineConfFile.GetOption(File.ReadAllText(conf), "output_name"));
    }

    private sealed class WritingDownloader : IFileDownloader
    {
        public Task DownloadAsync(Uri url, string destination, CancellationToken cancellationToken) =>
            File.WriteAllTextAsync(destination, "not the driver", cancellationToken);
    }
}
