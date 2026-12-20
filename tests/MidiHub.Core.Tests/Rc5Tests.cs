using MidiHub.Core;
using Xunit;

namespace MidiHub.Core.Tests;

public class Rc5Tests
{
    [Theory]
    [InlineData("BOSS RC-5", true)]
    [InlineData("RC-5", true)]
    [InlineData("2- RC5 MIDI", true)]
    [InlineData("BOSS RC-505", false)]
    [InlineData("RC-500", false)]
    [InlineData("FLOW 8 MIDI OUT", false)]
    [InlineData(null, false)]
    public void Recognises_rc5_ports(string? name, bool expected) => Assert.Equal(expected, Rc5.IsRc5(name));

    [Fact]
    public void Pad_press_and_release_are_cc_127_and_0_on_the_channel()
    {
        Assert.Equal(0xB0 | (80 << 8) | (127 << 16), Rc5.Press(1, 80, down: true));
        Assert.Equal(0xB3 | (87 << 8), Rc5.Press(4, 87, down: false));
    }

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(99, 0, 98)]
    [InlineData(1, 1, 1)]
    [InlineData(150, 0, 98)]
    public void Memory_maps_to_program_number(int memory, int firstProgram, int program)
    {
        int message = Rc5.Memory(2, memory, firstProgram);
        Assert.Equal(0xC1, message & 0xFF);
        Assert.Equal(program, (message >> 8) & 0x7F);
        Assert.Equal(Math.Clamp(memory, 1, 99), Rc5.MemoryOf(message, firstProgram));
    }

    [Fact]
    public void Program_outside_the_memories_is_ignored()
    {
        Assert.Null(Rc5.MemoryOf(0xC0 | (120 << 8), 0));
        Assert.Null(Rc5.MemoryOf(0xC0, 1));
    }

    [Fact]
    public void Clock_ticks_and_tempo_round_trip()
    {
        Assert.Equal(20.833, Rc5.TickMilliseconds(120), 3);
        Assert.Equal(120, Rc5.BpmFromTick(Rc5.TickMilliseconds(120)), 6);
        Assert.Equal(Rc5.MaxBpm, 60000.0 / (Rc5.TickMilliseconds(1000) * 24), 6);
    }

    [Fact]
    public void Tap_tempo_uses_the_average_gap()
    {
        Assert.Null(Rc5.BpmFromTaps(new[] { 1.0 }));
        Assert.Equal(120, Rc5.BpmFromTaps(new[] { 0.0, 0.5, 1.0, 1.5 })!.Value, 6);
        Assert.Equal(Rc5.MinBpm, Rc5.BpmFromTaps(new[] { 0.0, 10.0 })!.Value);
    }

    [Fact]
    public void Note_on_and_off_make_the_same_trigger()
    {
        string on = Rc5.TriggerOf("Pedal", 0x92 | (60 << 8) | (100 << 16));
        string off = Rc5.TriggerOf("Pedal", 0x82 | (60 << 8));
        Assert.Equal(on, off);
        Assert.Equal("Pedal|92|60", on);
        Assert.NotEqual(on, Rc5.TriggerOf("Other", 0x92 | (60 << 8) | (100 << 16)));
    }

    [Theory]
    [InlineData(0x90 | (60 << 8) | (1 << 16), true)]
    [InlineData(0x90 | (60 << 8), false)]
    [InlineData(0x80 | (60 << 8) | (64 << 16), false)]
    [InlineData(0xB0 | (64 << 8) | (127 << 16), true)]
    [InlineData(0xB0 | (64 << 8) | (63 << 16), false)]
    [InlineData(0xC0 | (5 << 8), true)]
    public void Presses_are_note_on_cc_on_or_program(int message, bool press) => Assert.Equal(press, Rc5.IsPress(message));

    [Fact]
    public void Settings_are_clamped_and_saved()
    {
        var config = new HubConfig();
        config.Rc5.Channel = 3;
        config.Rc5.Memory = 42;
        config.Rc5.Pads[0].Trigger = "Pedal|B0|64";
        var back = HubConfig.FromJson(config.ToJson());
        Assert.Equal(3, back.Rc5.Channel);
        Assert.Equal(42, back.Rc5.Memory);
        Assert.Equal("Pedal|B0|64", back.Rc5.Pads[0].Trigger);
        Assert.Equal(8, back.Rc5.Pads.Count);

        var bad = HubConfig.FromJson("{\"rc5\":{\"channel\":40,\"firstProgram\":7,\"memory\":0,\"bpm\":5,\"pads\":[{\"cc\":3}]}}");
        Assert.Equal(16, bad.Rc5.Channel);
        Assert.Equal(0, bad.Rc5.FirstProgram);
        Assert.Equal(1, bad.Rc5.Memory);
        Assert.Equal(Rc5.MinBpm, bad.Rc5.Bpm);
        Assert.Equal(Rc5.FirstCc, Assert.Single(bad.Rc5.Pads).Cc);

        Assert.Equal(8, HubConfig.FromJson("{}").Rc5.Pads.Count);
        Assert.False(new HubConfig().IsModuleOn(HubModules.Rc5));
    }
}
