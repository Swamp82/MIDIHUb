using MidiHub.Core;
using Xunit;

namespace MidiHub.Core.Tests;

public class CcMappingTests
{
    private static int Cc(int channel, int cc, int value) => 0xB0 | (channel - 1) | (cc << 8) | (value << 16);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(127, 127)]
    [InlineData(64, 64)]
    public void Default_range_passes_values_through(int input, int output) =>
        Assert.Equal(output, CcMapping.Scale(new CcMap(), input));

    [Fact]
    public void Ranges_rescale_clamp_and_invert()
    {
        var map = new CcMap { InMin = 0, InMax = 127, OutMin = 20, OutMax = 100 };
        Assert.Equal(20, CcMapping.Scale(map, 0));
        Assert.Equal(100, CcMapping.Scale(map, 127));
        Assert.Equal(60, CcMapping.Scale(map, 64));

        map = new CcMap { InMin = 40, InMax = 80, OutMin = 0, OutMax = 127 };
        Assert.Equal(0, CcMapping.Scale(map, 10));
        Assert.Equal(127, CcMapping.Scale(map, 120));

        map = new CcMap { Invert = true };
        Assert.Equal(127, CcMapping.Scale(map, 0));
        Assert.Equal(0, CcMapping.Scale(map, 127));

        map = new CcMap { OutMin = 100, OutMax = 0 }; // a backwards range also inverts
        Assert.Equal(100, CcMapping.Scale(map, 0));

        map = new CcMap { InMin = 64, InMax = 64 }; // a switch: below 64 → min, from 64 → max
        Assert.Equal(0, CcMapping.Scale(map, 63));
        Assert.Equal(127, CcMapping.Scale(map, 64));
    }

    [Fact]
    public void Matches_input_channel_and_cc()
    {
        var map = new CcMap { Input = "SMK-37", InChannel = 2, InCc = 74, Output = "FLOW 8" };
        Assert.True(CcMapping.Matches(map, "SMK-37", Cc(2, 74, 10)));
        Assert.False(CcMapping.Matches(map, "Casio", Cc(2, 74, 10)));
        Assert.False(CcMapping.Matches(map, "SMK-37", Cc(1, 74, 10)));
        Assert.False(CcMapping.Matches(map, "SMK-37", Cc(2, 75, 10)));
        Assert.False(CcMapping.Matches(map, "SMK-37", 0x91 | (74 << 8) | (10 << 16)));

        map.Input = null;
        map.InChannel = 0;
        Assert.True(CcMapping.Matches(map, "Casio", Cc(16, 74, 10)));
        map.Enabled = false;
        Assert.False(CcMapping.Matches(map, "Casio", Cc(16, 74, 10)));
    }

    [Fact]
    public void Translates_to_the_output_channel_and_cc()
    {
        var map = new CcMap { InCc = 74, OutChannel = 1, OutCc = 7, OutMax = 100 };
        Assert.Equal(Cc(1, 7, 100), CcMapping.Translate(map, Cc(5, 74, 127)));
    }

    [Fact]
    public void Mapper_sends_only_to_connected_outputs_and_remembers_values()
    {
        var sent = new List<(string, int)>();
        var flow8 = new CcMap { Input = "SMK-37", InCc = 74, Output = "FLOW 8", OutCc = 7 };
        var unplugged = new CcMap { Input = "SMK-37", InCc = 74, Output = "Gone", OutCc = 1 };
        var off = new CcMap { Input = "SMK-37", InCc = 74, Output = "FLOW 8", OutCc = 8, Enabled = false };
        var mapper = new CcMapper();
        mapper.Update(new[] { flow8, unplugged, off }, name => name == "FLOW 8" ? m => sent.Add((name, m)) : null);

        Assert.Equal(1, mapper.Process("SMK-37", Cc(1, 74, 90)));
        Assert.Equal(new[] { ("FLOW 8", Cc(1, 7, 90)) }, sent);
        Assert.Equal(0, mapper.Process("SMK-37", 0x90 | (60 << 8) | (100 << 16)));
        Assert.Equal((90, 90), mapper.Last(flow8.Id) is { } last ? (last.In, last.Out) : (-1, -1));
        Assert.Null(mapper.Last(unplugged.Id));

        flow8.OutCc = 10; // editing the map later doesn't change the live copy until the next update
        mapper.Process("SMK-37", Cc(1, 74, 1));
        Assert.Equal(Cc(1, 7, 1), sent[^1].Item2);
    }

    [Fact]
    public void Flow8_targets_include_the_channel_faders()
    {
        Assert.Contains(CcMapping.Flow8Targets, t => t.Name == "Ch 1 fader" && t.Channel == 1 && t.Cc == 7);
        Assert.Contains(CcMapping.Flow8Targets, t => t.Name == "Main level" && t.Channel == 8 && t.Cc == 7);
    }

    [Fact]
    public void Maps_and_clock_settings_are_saved_and_cleaned()
    {
        var config = new HubConfig();
        config.CcMaps.Add(new CcMap { Name = "Knob", Input = "SMK-37", InCc = 74, Output = "FLOW 8", OutCc = 7, OutMin = 10, Invert = true });
        config.Clock.Bpm = 96;
        config.Clock.Source = "RC-5";
        config.Clock.Outputs.Add("FM-1");
        config.Clock.TapTrigger = "Pedal|B0|64";

        var back = HubConfig.FromJson(config.ToJson());
        var map = Assert.Single(back.CcMaps);
        Assert.Equal(("Knob", "SMK-37", 74, 7, 10, true), (map.Name, map.Input, map.InCc, map.OutCc, map.OutMin, map.Invert));
        Assert.Equal(96, back.Clock.Bpm);
        Assert.Equal("RC-5", back.Clock.Source);
        Assert.Equal(new[] { "FM-1" }, back.Clock.Outputs);
        Assert.Equal("Pedal|B0|64", back.Clock.TapTrigger);

        var bad = HubConfig.FromJson("""
            {"clock":{"bpm":999,"source":"","outputs":["A","A",""]},
             "ccMaps":[{"input":"","inChannel":30,"inCc":300,"outChannel":0,"inMin":100,"inMax":20}]}
            """);
        Assert.Equal(Rc5.MaxBpm, bad.Clock.Bpm);
        Assert.Null(bad.Clock.Source);
        Assert.Equal(new[] { "A" }, bad.Clock.Outputs);
        var m = Assert.Single(bad.CcMaps);
        Assert.Null(m.Input);
        Assert.Equal((16, 127, 1, 20, 100), (m.InChannel, m.InCc, m.OutChannel, m.InMin, m.InMax));
        Assert.False(new HubConfig().IsModuleOn(HubModules.Clock));
        Assert.False(new HubConfig().IsModuleOn(HubModules.CcMap));
    }

    [Fact]
    public void Scene_tempo_is_saved_and_clamped()
    {
        var config = new HubConfig();
        config.Scenes.List.Add(new Scene { Name = "Fast", Bpm = 172 });
        Assert.Equal(172, HubConfig.FromJson(config.ToJson()).Scenes.List[0].Bpm);
        Assert.Equal(Rc5.MinBpm, HubConfig.FromJson("""{"scenes":{"list":[{"name":"x","bpm":1}]}}""").Scenes.List[0].Bpm);
    }
}
