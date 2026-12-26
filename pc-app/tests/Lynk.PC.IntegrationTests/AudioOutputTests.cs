using Lynk.PC.Infrastructure;

namespace Lynk.PC.IntegrationTests;

public sealed class AudioOutputTests
{
    private const string ToolOutput = """
        ====== Found 3 audio devices ======
        ===== Device =====
        Device ID           : {0.0.0.00000000}.{aaa}
        Device name         : Speakers (Sound Blaster Play! 3)
        Device state        : Active

        ===== Device =====
        Device ID           : {0.0.0.00000000}.{bbb}
        Device name         : Headphones (Unplugged)
        Device state        : Unplugged

        ===== Device =====
        Device ID           : {0.0.0.00000000}.{ccc}
        Device name         : Reproduktory (PRO X 2 LIGHTSPEED)
        Device state        : Active
        """;

    [Fact]
    public void Lists_only_active_devices_with_their_ids()
    {
        var devices = AudioDevices.Parse(ToolOutput);
        Assert.Equal(["{0.0.0.00000000}.{aaa}", "{0.0.0.00000000}.{ccc}"], devices.Select(d => d.Id));
        Assert.Equal("Speakers (Sound Blaster Play! 3)", devices[0].Name);
    }

    [Fact]
    public void Chosen_device_is_written_and_replaces_an_earlier_one()
    {
        var text = SunshineConfigurator.ApplyAudioSink("a = 1\naudio_sink = old\n", "new", "old");
        Assert.Equal("a = 1\naudio_sink = new\n", text);
    }

    [Fact]
    public void Clearing_removes_only_what_Lynk_wrote()
    {
        Assert.Equal("a = 1\n", SunshineConfigurator.ApplyAudioSink("a = 1\naudio_sink = mine\n", null, "mine").Replace("\r", "") + "");
        const string byHand = "a = 1\naudio_sink = byhand\n";
        Assert.Equal(byHand, SunshineConfigurator.ApplyAudioSink(byHand, null, "mine"));
        Assert.Equal(byHand, SunshineConfigurator.ApplyAudioSink(byHand, null, null));
    }
}
