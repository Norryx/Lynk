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

    [Fact]
    public async Task A_download_with_the_wrong_hash_is_not_installed()
    {
        var created = false;
        var installer = new VirtualDisplayInstaller(new("1", new Uri("https://example.invalid/driver.zip"), new string('0', 64)),
            new WritingDownloader(), () => false, _ => created = true, _ => created = true, _dir);

        Assert.False(await installer.EnsureInstalledAsync());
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
