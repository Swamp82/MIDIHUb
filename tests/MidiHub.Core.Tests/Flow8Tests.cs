using MidiHub.Core;
using Xunit;

namespace MidiHub.Core.Tests;

public class Flow8Tests
{
    private static (int Status, int D1, int D2) Unpack(int m) => (m & 0xFF, (m >> 8) & 0x7F, (m >> 16) & 0x7F);

    [Theory]
    [InlineData("FLOW 8")]
    [InlineData("2- FLOW 8")]
    [InlineData("Behringer FLOW-8 MIDI")]
    [InlineData("flow8")]
    public void Recognises_flow8_port_names(string name) => Assert.True(Flow8.IsFlow8(name));

    [Theory]
    [InlineData("CASIO USB-MIDI")]
    [InlineData("FM-1 Midi")]
    [InlineData("Workflow 80")]
    [InlineData(null)]
    public void Ignores_other_port_names(string? name) => Assert.False(Flow8.IsFlow8(name));

    [Fact]
    public void Input_level_is_cc7_on_the_channel_of_the_input()
    {
        Assert.Equal((0xB2, 7, 100), Unpack(Flow8.Input(2, Flow8InputParam.Level, 100)));
        Assert.Equal((0xB6, 5, 127), Unpack(Flow8.Switch(Flow8.UsbBtInput, Flow8InputParam.Mute, true)));
        Assert.Equal((0xB0, 17, 0), Unpack(Flow8.Input(0, Flow8InputParam.SendFx2, 0)));
    }

    [Fact]
    public void Compressor_is_capped_at_100_percent() =>
        Assert.Equal((0xB0, 11, 100), Unpack(Flow8.Input(0, Flow8InputParam.Compressor, 127)));

    [Fact]
    public void Channel_capabilities_follow_the_hardware()
    {
        Assert.True(Flow8.Supports(0, Flow8InputParam.Phantom));
        Assert.True(Flow8.Supports(1, Flow8InputParam.Phantom));
        Assert.False(Flow8.Supports(2, Flow8InputParam.Phantom));
        Assert.False(Flow8.Supports(Flow8.UsbBtInput, Flow8InputParam.Gain));
        Assert.True(Flow8.Supports(Flow8.UsbBtInput, Flow8InputParam.EqHigh));
        Assert.True(Flow8.IsStereo(4));
        Assert.False(Flow8.IsStereo(3));
    }

    [Fact]
    public void Buses_use_channels_8_to_12()
    {
        Assert.Equal((0xB7, 7, 90), Unpack(Flow8.BusLevel(Flow8Bus.Main, 90)));
        Assert.Equal((0xB8, 8, 10), Unpack(Flow8.BusLimiter(Flow8Bus.Mon1, 10)));
        Assert.Equal((0xB9, 19, 64), Unpack(Flow8.BusEq(Flow8Bus.Mon2, 8, 64)));
        Assert.Equal((0xBB, 7, 1), Unpack(Flow8.BusLevel(Flow8Bus.Fx2, 1)));
        Assert.Equal((0xB7, 10, 0), Unpack(Flow8.BusBalance(0)));
        Assert.False(Flow8.HasLimiterAndEq(Flow8Bus.Fx1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Flow8.BusEq(Flow8Bus.Main, 9, 64));
    }

    [Fact]
    public void Effects_and_global_controls()
    {
        Assert.Equal((0xCD, 5, 0), Unpack(Flow8.FxPreset(0, 5)));
        Assert.Equal((0xCE, 16, 0), Unpack(Flow8.FxPreset(1, 99)));
        Assert.Equal((0xBE, 1, 100), Unpack(Flow8.FxParam1(1, 120)));
        Assert.Equal((0xBD, 2, 127), Unpack(Flow8.FxParam2(0, true)));
        Assert.Equal((0xCF, 3, 0), Unpack(Flow8.Snapshot(3)));
        Assert.Equal((0xCF, 16, 0), Unpack(Flow8.ResetMixer()));
        Assert.Equal((0xBF, 1, 127), Unpack(Flow8.FxMute(true)));
        Assert.Equal((0x9F, 0, 127), Unpack(Flow8.TapTempo()));
        Assert.Throws<ArgumentOutOfRangeException>(() => Flow8.Snapshot(16));
    }

    [Fact]
    public void Value_text_matches_the_mixer_scales()
    {
        Assert.Equal("OFF", Flow8.LevelText(0));
        Assert.Equal("-70 dB", Flow8.LevelText(1));
        Assert.Equal("+10 dB", Flow8.LevelText(127));
        Assert.Equal("-0.2 dB", Flow8.LevelText(Flow8.UnityLevel)); // closest step to 0 dB
        Assert.Equal("0 dB", Flow8.EqText(64));
        Assert.Equal("-15 dB", Flow8.EqText(0));
        Assert.Equal("+15 dB", Flow8.EqText(127));
        Assert.Equal("C", Flow8.PanText(64));
        Assert.Equal("L100", Flow8.PanText(0));
        Assert.Equal("R100", Flow8.PanText(127));
    }

    [Fact]
    public void Panel_values_survive_a_save_and_load()
    {
        var config = new HubConfig { Flow8Output = "FLOW 8" };
        config.Flow8["cc:0:7"] = 99;
        var loaded = HubConfig.FromJson(config.ToJson());
        Assert.Equal(99, loaded.Flow8["cc:0:7"]);
        Assert.Equal("FLOW 8", loaded.Flow8Output);
        Assert.NotNull(HubConfig.FromJson("{\"flow8\":null}").Flow8);
    }
}
