using MidiHub.Core;
using Xunit;

namespace MidiHub.Core.Tests;

public class Flow8DumpTests
{
    private static byte[] EmptyDump()
    {
        var data = new byte[3068];
        new byte[] { 0xF0, 0x00, 0x20, 0x32, 0x21, 0x00, 0x46, 0x4C, 0x4F, 0x57 }.CopyTo(data, 0);
        data[^1] = 0xF7;
        return data;
    }

    [Fact]
    public void Recognises_only_flow8_settings_copies()
    {
        Assert.True(Flow8Dump.IsDump(EmptyDump()));
        Assert.False(Flow8Dump.IsDump(new byte[] { 0xF0, 0x7E, 0x7F, 0x06, 0x01, 0xF7 }));
        var other = EmptyDump();
        other[4] = 0x20; // another Behringer model
        Assert.False(Flow8Dump.IsDump(other));
        Assert.Empty(Flow8Dump.Read(other));
    }

    [Theory]
    [InlineData("cc:0:7", 10f, 127)]     // Ch 1 fader at +10 dB
    [InlineData("cc:0:7", -144f, 0)]     // off
    [InlineData("cc:3:7", 0f, 111)]      // Ch 4 at about 0 dB
    [InlineData("cc:6:14", -70f, 1)]     // USB/BT send to Mon 1 at the bottom
    [InlineData("cc:7:7", -28.4f, 67)]   // Main fader
    public void Reads_levels(string key, float db, int expected)
    {
        var data = EmptyDump();
        Flow8Dump.Write(data, key, db);
        Assert.Equal(expected, Flow8Dump.Read(data)[key]);
    }

    [Fact]
    public void Reads_negative_values_that_need_the_moved_top_bit()
    {
        // -28.43 dB has the sign bit set: only correct if bit 7 is restored from the MSB byte.
        var data = EmptyDump();
        Flow8Dump.Write(data, "cc:1:7", -28.43f);
        Assert.Equal(Flow8Dump.ToControl(Flow8Value.Level, -28.43), Flow8Dump.Read(data)["cc:1:7"]);
    }

    [Fact]
    public void Converts_to_the_panel_scales()
    {
        Assert.Equal(64, Flow8Dump.ToControl(Flow8Value.Eq, 0));
        Assert.Equal(0, Flow8Dump.ToControl(Flow8Value.Eq, -15));
        Assert.Equal(127, Flow8Dump.ToControl(Flow8Value.Eq, 15));
        Assert.Equal(64, Flow8Dump.ToControl(Flow8Value.Pan, 0));
        Assert.Equal(0, Flow8Dump.ToControl(Flow8Value.Pan, -1));
        Assert.Equal(127, Flow8Dump.ToControl(Flow8Value.Pan, 1));
        Assert.Equal(50, Flow8Dump.ToControl(Flow8Value.Compressor, 0.5));
        Assert.Equal(0, Flow8Dump.ToControl(Flow8Value.Gain, -20));
        Assert.Equal(127, Flow8Dump.ToControl(Flow8Value.Gain, 60));
        Assert.Equal(127, Flow8Dump.ToControl(Flow8Value.Limiter, 0));
        Assert.Equal(0, Flow8Dump.ToControl(Flow8Value.Level, -100));
        Assert.Equal(127, Flow8Dump.ToControl(Flow8Value.Level, 10));
    }

    [Fact]
    public void Level_scale_matches_the_one_the_panel_shows()
    {
        // Reading a value back must land on the same step the panel displays for it.
        for (int cc = 1; cc <= 127; cc++)
        {
            double db = -70 + (cc - 1) * 80.0 / 126;
            Assert.Equal(cc, Flow8Dump.ToControl(Flow8Value.Level, db));
        }
    }

    [Fact]
    public void Reads_switches_low_cut_and_effects()
    {
        var data = EmptyDump();
        data[0x04CC] = 1;                  // Ch 1 mute
        data[0x04E6] = 1;                  // USB/BT solo
        data[0x0737] = 1;                  // Ch 1 48 V
        data[0x0742] = 0x2C; data[0x0743] = 0x02; // 300 Hz = 44 + 2 * 128
        data[0x0BC9] = 5;                  // FX 1 preset 5
        data[0x0BC5] = 80;                 // FX 1 parameter 1
        data[0x0BCF] = 1;                  // FX 2 parameter 2 = B

        var read = Flow8Dump.Read(data);
        Assert.Equal(127, read["cc:0:5"]);
        Assert.Equal(0, read["cc:1:5"]);
        Assert.Equal(127, read["cc:6:6"]);
        Assert.Equal(127, read["cc:0:12"]);
        Assert.Equal(61, read["cc:0:9"]);
        Assert.Equal(5, read["pc:13"]);
        Assert.Equal(80, read["cc:13:1"]);
        Assert.Equal(127, read["cc:14:2"]);
        Assert.False(read.ContainsKey("pc:14")); // preset 0 = not set
    }

    [Fact]
    public void Every_synced_key_is_a_real_panel_control()
    {
        foreach (var key in Flow8Dump.FloatKeys)
        {
            var parts = key.Split(':');
            int ch = int.Parse(parts[1]), cc = int.Parse(parts[2]);
            if (ch < Flow8.InputCount)
                Assert.True(Enum.IsDefined(typeof(Flow8InputParam), cc), key);
            else
                Assert.True(cc is 7 or 8 or 10 || cc is >= 11 and <= 19, key);
        }
    }

    [Fact]
    public void Read_back_tolerates_rounding_only()
    {
        Assert.True(Flow8Dump.Matches(100, 101));
        Assert.True(Flow8Dump.Matches(64, 62));
        Assert.False(Flow8Dump.Matches(100, 90));
    }

    [Fact]
    public void A_truncated_copy_is_ignored_not_crashed_on()
    {
        var data = EmptyDump()[..2100];
        var read = Flow8Dump.Read(data);
        Assert.False(read.ContainsKey("cc:7:19")); // past the end
        Assert.True(read.ContainsKey("cc:0:7"));
    }

    [Fact]
    public void Sync_settings_are_saved()
    {
        var config = new HubConfig { Flow8SyncSeconds = 2 };
        config.Flow8SyncSkip.Add("cc:0:9");
        var loaded = HubConfig.FromJson(config.ToJson());
        Assert.Equal(2, loaded.Flow8SyncSeconds);
        Assert.Contains("cc:0:9", loaded.Flow8SyncSkip);
        Assert.Equal(600, HubConfig.FromJson("{\"flow8SyncSeconds\":99999}").Flow8SyncSeconds);
    }
}
