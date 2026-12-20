using MidiHub.Core;
using Xunit;

namespace MidiHub.Core.Tests;

public class DeviceStyleTests
{
    [Theory]
    [InlineData("CASIO USB-MIDI", DeviceKind.Keyboard)]
    [InlineData("FM-1 Midi", DeviceKind.Synth)]
    [InlineData("Microsoft GS Wavetable Synth", DeviceKind.Computer)]
    [InlineData("MPD218", DeviceKind.Pads)]
    [InlineData("MidiPort", DeviceKind.Interface)]
    [InlineData("Something", DeviceKind.Generic)]
    public void GuessesKindFromName(string name, DeviceKind expected) =>
        Assert.Equal(expected, DeviceStyles.Guess(name));

    [Fact]
    public void ChosenStyleWinsAndSurvivesSaving()
    {
        var config = new HubConfig();
        DeviceStyles.Set(config, "MidiPort", "#E5484D", DeviceKind.Wireless);
        var loaded = HubConfig.FromJson(config.ToJson());
        Assert.Equal("#E5484D", DeviceStyles.ColorOf(loaded, "MidiPort"));
        Assert.Equal(DeviceKind.Wireless, DeviceStyles.KindOf(loaded, "MidiPort"));
    }

    [Fact]
    public void ResettingToAutomaticRemovesTheEntry()
    {
        var config = new HubConfig();
        DeviceStyles.Set(config, "X", "#4F8CFF", DeviceKind.Pads);
        DeviceStyles.Set(config, "X", null, DeviceKind.Auto);
        Assert.Empty(config.Styles);
    }

    [Fact]
    public void AutomaticColourIsStableAndFromThePalette()
    {
        var config = new HubConfig();
        var c = DeviceStyles.ColorOf(config, "CASIO USB-MIDI");
        Assert.Equal(c, DeviceStyles.ColorOf(config, "CASIO USB-MIDI"));
        Assert.Contains(c, DeviceStyles.Palette);
    }

    [Fact]
    public void OldConfigWithoutStylesLoads()
    {
        var loaded = HubConfig.FromJson("{\"version\":2,\"routes\":[]}");
        Assert.NotNull(loaded.Styles);
    }

    [Fact]
    public void DuplicateNamesAreAmbiguousAndGetPerPortStyles()
    {
        var names = new[] { "USB MIDI Interface", "USB MIDI Interface (2)", "CASIO USB-MIDI" };
        Assert.True(DeviceNaming.IsAmbiguous("USB MIDI Interface", names));
        Assert.True(DeviceNaming.IsAmbiguous("USB MIDI Interface (2)", names));
        Assert.False(DeviceNaming.IsAmbiguous("CASIO USB-MIDI", names));

        Assert.Equal("in:USB MIDI Interface (2)", DeviceStyles.KeyFor("in:USB MIDI Interface (2)", names));
        Assert.Equal("CASIO USB-MIDI", DeviceStyles.KeyFor("out:CASIO USB-MIDI", names));
        Assert.Equal("USB MIDI Interface (2)", DeviceStyles.DeviceOf("in:USB MIDI Interface (2)"));
    }

    [Fact]
    public void InvalidHandEditedStylesAreCleanedOnLoad()
    {
        var config = HubConfig.FromJson("""{ "version": 2, "styles": { "Casio": { "color": "#abc", "icon": "Synth" } } }""");
        Assert.Null(config.Styles["Casio"].Color);
        Assert.Equal(DeviceKind.Synth, config.Styles["Casio"].Icon);
    }
}
