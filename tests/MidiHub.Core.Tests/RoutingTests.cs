using MidiHub.Core;
using Xunit;

namespace MidiHub.Core.Tests;

internal sealed class FakeSink : IMidiOutputSink
{
    public FakeSink(string name) => Name = name;
    public string Name { get; }
    public List<int> Short { get; } = new();
    public List<byte[]> SysEx { get; } = new();
    public void SendShort(int message) => Short.Add(message);
    public void SendSysEx(byte[] data) => SysEx.Add(data);
}

public class RouteProcessorTests
{
    private static int Msg(int status, int d1 = 0, int d2 = 0) => status | (d1 << 8) | (d2 << 16);

    private static int[] Run(Route r, int message)
    {
        var p = new RouteProcessor(r);
        return Run(p, message);
    }

    private static int[] Run(RouteProcessor p, int message)
    {
        Span<int> buf = stackalloc int[RouteProcessor.MaxOutput];
        int n = p.Process(message, buf);
        return buf[..n].ToArray();
    }

    [Fact]
    public void PlainRoutePassesEverythingUnchanged()
    {
        var r = new Route();
        Assert.Equal(new[] { Msg(0x90, 60, 100) }, Run(r, Msg(0x90, 60, 100)));
        Assert.Equal(new[] { Msg(0xB3, 7, 90) }, Run(r, Msg(0xB3, 7, 90)));
        Assert.Equal(new[] { Msg(0xE0, 0, 64) }, Run(r, Msg(0xE0, 0, 64)));
        Assert.Equal(new[] { Msg(0xC5, 12) }, Run(r, Msg(0xC5, 12)));
        Assert.Equal(new[] { 0xF8 }, Run(r, 0xF8));
        Assert.Equal(new[] { Msg(0xF2, 5, 1) }, Run(r, Msg(0xF2, 5, 1)));
    }

    [Fact]
    public void ActiveSensingBlockedByDefault()
    {
        Assert.Empty(Run(new Route(), 0xFE));
        Assert.Equal(new[] { 0xFE }, Run(new Route { Pass = MessageFilter.All }, 0xFE));
    }

    [Fact]
    public void InputChannelFilterAndOutputRemap()
    {
        var r = new Route { InputChannel = 2, OutputChannel = 10 };
        Assert.Empty(Run(r, Msg(0x90, 60, 100)));                          // ch1 blocked
        Assert.Equal(new[] { Msg(0x99, 60, 100) }, Run(r, Msg(0x91, 60, 100))); // ch2 → ch10
        Assert.Equal(new[] { Msg(0xB9, 64, 127) }, Run(r, Msg(0xB1, 64, 127)));
    }

    [Fact]
    public void SplitAndTranspose()
    {
        var r = new Route { LowNote = 60, HighNote = 72, Transpose = -12 };
        Assert.Empty(Run(r, Msg(0x90, 59, 100)));
        Assert.Empty(Run(r, Msg(0x90, 73, 100)));
        Assert.Equal(new[] { Msg(0x90, 48, 100) }, Run(r, Msg(0x90, 60, 100)));
    }

    [Fact]
    public void TransposeOutOfRangeIsDropped()
    {
        Assert.Empty(Run(new Route { Transpose = 12 }, Msg(0x90, 120, 100)));
    }

    [Fact]
    public void NoteOffReleasesNoteAsOriginallyPlayedEvenAfterSettingsChange()
    {
        var r = new Route { Transpose = 5, OutputChannel = 3 };
        var p = new RouteProcessor(r);
        Assert.Equal(new[] { Msg(0x92, 65, 100) }, Run(p, Msg(0x90, 60, 100)));

        r.Transpose = 0;
        r.OutputChannel = 0;
        r.HighNote = 50; // key is now even outside the split

        Assert.Equal(new[] { Msg(0x82, 65, 0) }, Run(p, Msg(0x80, 60, 0)));
        Assert.Equal(0, p.HeldCount);
    }

    [Fact]
    public void NoteOnWithZeroVelocityCountsAsNoteOff()
    {
        var p = new RouteProcessor(new Route { Transpose = 2 });
        Run(p, Msg(0x90, 60, 90));
        Assert.Equal(new[] { Msg(0x90, 62, 0) }, Run(p, Msg(0x90, 60, 0)));
        Assert.Equal(0, p.HeldCount);
    }

    [Fact]
    public void RetriggerWithChangedSettingsReleasesOldNoteFirst()
    {
        var r = new Route();
        var p = new RouteProcessor(r);
        Run(p, Msg(0x90, 60, 90));
        r.Transpose = 12;
        var result = Run(p, Msg(0x90, 60, 90));
        Assert.Equal(new[] { Msg(0x80, 60, 64), Msg(0x90, 72, 90) }, result);
    }

    [Fact]
    public void VelocityScaleAndFixedVelocity()
    {
        Assert.Equal(new[] { Msg(0x90, 60, 50) }, Run(new Route { VelocityScale = 50 }, Msg(0x90, 60, 100)));
        Assert.Equal(new[] { Msg(0x90, 60, 127) }, Run(new Route { VelocityScale = 200 }, Msg(0x90, 60, 100)));
        Assert.Equal(new[] { Msg(0x90, 60, 1) }, Run(new Route { VelocityScale = 1 }, Msg(0x90, 60, 10)));
        Assert.Equal(new[] { Msg(0x90, 60, 80) }, Run(new Route { FixedVelocity = 80 }, Msg(0x90, 60, 3)));
    }

    [Fact]
    public void MessageTypeFilters()
    {
        var r = new Route { Pass = MessageFilter.Notes };
        Assert.Single(Run(r, Msg(0x90, 60, 100)));
        Assert.Empty(Run(r, Msg(0xB0, 1, 10)));
        Assert.Empty(Run(r, Msg(0xE0, 0, 64)));
        Assert.Empty(Run(r, 0xF8));
        Assert.Empty(Run(r, 0xFA));
    }

    [Fact]
    public void ReleaseAllReturnsNoteOffs()
    {
        var p = new RouteProcessor(new Route { OutputChannel = 2 });
        Run(p, Msg(0x90, 60, 100));
        Run(p, Msg(0x90, 64, 100));
        var offs = p.ReleaseAll();
        Assert.Equal(2, offs.Count);
        Assert.Contains(Msg(0x81, 60, 64), offs);
        Assert.Contains(Msg(0x81, 64, 64), offs);
        Assert.Empty(p.ReleaseAll());
    }
}

public class MidiRouterTests
{
    private static int Msg(int status, int d1 = 0, int d2 = 0) => status | (d1 << 8) | (d2 << 16);

    [Fact]
    public void ThreeKeyboardsMergeIntoOneSynthAndSplitToAnother()
    {
        var synthA = new FakeSink("Synth A");
        var synthB = new FakeSink("Synth B");
        var sinks = new Dictionary<string, IMidiOutputSink> { ["Synth A"] = synthA, ["Synth B"] = synthB };

        var routes = new List<Route>
        {
            new() { Input = "Keys 1", Output = "Synth A" },
            new() { Input = "Keys 2", Output = "Synth A", OutputChannel = 2 },
            new() { Input = "Keys 3", Output = "Synth A", HighNote = 59 },
            new() { Input = "Keys 3", Output = "Synth B", LowNote = 60 },
        };
        var router = new MidiRouter();
        router.Update(routes, n => sinks.GetValueOrDefault(n));

        router.RouteShort("Keys 1", Msg(0x90, 60, 100));
        router.RouteShort("Keys 2", Msg(0x90, 61, 100));
        router.RouteShort("Keys 3", Msg(0x90, 40, 100));
        router.RouteShort("Keys 3", Msg(0x90, 80, 100));

        Assert.Equal(new[] { Msg(0x90, 60, 100), Msg(0x91, 61, 100), Msg(0x90, 40, 100) }, synthA.Short);
        Assert.Equal(new[] { Msg(0x90, 80, 100) }, synthB.Short);
    }

    [Fact]
    public void DisablingARouteReleasesItsHeldNotes()
    {
        var synth = new FakeSink("Synth");
        var route = new Route { Input = "Keys", Output = "Synth", Transpose = 12 };
        var router = new MidiRouter();
        router.Update(new[] { route }, _ => synth);

        router.RouteShort("Keys", Msg(0x90, 60, 100));
        route.Enabled = false;
        router.Update(new[] { route }, _ => synth);

        Assert.Equal(new[] { Msg(0x90, 72, 100), Msg(0x80, 72, 64) }, synth.Short);
        Assert.Equal(0, router.RouteShort("Keys", Msg(0x80, 60, 0)));
    }

    [Fact]
    public void EditingARouteInPlaceKeepsHeldNotes()
    {
        var synth = new FakeSink("Synth");
        var route = new Route { Input = "Keys", Output = "Synth" };
        var router = new MidiRouter();
        router.Update(new[] { route }, _ => synth);

        router.RouteShort("Keys", Msg(0x90, 60, 100));
        route.Transpose = 7;
        router.Update(new[] { route }, _ => synth);
        router.RouteShort("Keys", Msg(0x80, 60, 0));

        // No forced release on update; the key's own note-off releases the note originally played.
        Assert.Equal(new[] { Msg(0x90, 60, 100), Msg(0x80, 60, 0) }, synth.Short);
    }

    [Fact]
    public void ChangingTheOutputReleasesNotesOnTheOldOutput()
    {
        var a = new FakeSink("A");
        var b = new FakeSink("B");
        var route = new Route { Input = "Keys", Output = "A" };
        var router = new MidiRouter();
        Func<string, IMidiOutputSink?> resolve = n => n == "A" ? a : b;
        router.Update(new[] { route }, resolve);
        router.RouteShort("Keys", Msg(0x90, 60, 100));

        route.Output = "B";
        router.Update(new[] { route }, resolve);

        Assert.Equal(Msg(0x80, 60, 64), a.Short.Last());
        Assert.Empty(b.Short);
    }

    [Fact]
    public void MissingOutputMeansRouteIsInactive()
    {
        var route = new Route { Input = "Keys", Output = "Unplugged" };
        var router = new MidiRouter();
        router.Update(new[] { route }, _ => null);
        Assert.False(router.IsActive(route.Id));
        Assert.Equal(0, router.RouteShort("Keys", Msg(0x90, 60, 100)));
    }

    [Fact]
    public void SysExFollowsFilter()
    {
        var synth = new FakeSink("Synth");
        var router = new MidiRouter();
        var on = new Route { Input = "K", Output = "Synth" };
        router.Update(new[] { on }, _ => synth);
        var data = new byte[] { 0xF0, 0x7E, 0x7F, 0x06, 0x01, 0xF7 };
        Assert.Equal(1, router.RouteSysEx("K", data));

        on.Pass &= ~MessageFilter.SysEx;
        Assert.Equal(0, router.RouteSysEx("K", data));
        Assert.Single(synth.SysEx);
    }
}

public class MiscTests
{
    [Fact]
    public void DuplicateDeviceNamesGetNumbered()
    {
        var names = DeviceNaming.MakeUnique(new[] { "USB MIDI Interface", "Piano", "USB MIDI Interface", "USB MIDI Interface" });
        Assert.Equal(new[] { "USB MIDI Interface", "Piano", "USB MIDI Interface (2)", "USB MIDI Interface (3)" }, names);
    }

    [Fact]
    public void NoteNames()
    {
        Assert.Equal("C4", MidiText.NoteName(60));
        Assert.Equal("C-1", MidiText.NoteName(0));
        Assert.Equal("G9", MidiText.NoteName(127));
        Assert.Equal("A#3", MidiText.NoteName(58));
    }

    [Fact]
    public void DescribeAndHex()
    {
        Assert.Contains("Note On", MidiText.Describe(0x90 | (60 << 8) | (100 << 16)));
        Assert.Contains("Sustain", MidiText.Describe(0xB0 | (64 << 8) | (127 << 16)));
        Assert.Equal("90 3C 64", MidiText.Hex(0x90 | (60 << 8) | (100 << 16)));
        Assert.Equal("C0 05", MidiText.Hex(0xC0 | (5 << 8)));
        Assert.Equal("F8", MidiText.Hex(0xF8));
    }

    [Fact]
    public void ConfigRoundTripsAndNormalizes()
    {
        var config = new HubConfig();
        config.Routes.Add(new Route { Input = "A", Output = "B", Transpose = 99, LowNote = 80, HighNote = 20, Pass = MessageFilter.Notes | MessageFilter.SysEx });
        config.Aliases[BoardKeys.Input("USB MIDI Interface (2)")] = "Stage piano";

        var loaded = HubConfig.FromJson(config.ToJson());
        var r = Assert.Single(loaded.Routes);
        Assert.Equal(48, r.Transpose);
        Assert.Equal(20, r.LowNote);
        Assert.Equal(80, r.HighNote);
        Assert.Equal(MessageFilter.Notes | MessageFilter.SysEx, r.Pass);
        Assert.Equal("Stage piano", loaded.InputName("USB MIDI Interface (2)"));
        // The output with the same Windows name is a separate port and keeps its own name.
        Assert.Equal("USB MIDI Interface (2)", loaded.OutputName("USB MIDI Interface (2)"));
    }

    [Fact]
    public void OldSharedNicknamesAreDropped()
    {
        var loaded = HubConfig.FromJson("""{ "version": 1, "aliases": { "USB MIDI": "Casio", "in:Other": "Keys" } }""");
        Assert.Equal("USB MIDI", loaded.InputName("USB MIDI"));
        Assert.Equal("USB MIDI", loaded.OutputName("USB MIDI"));
        Assert.Equal("Keys", loaded.InputName("Other"));
    }

    [Fact]
    public void BoardLayoutRoundTrips()
    {
        var config = new HubConfig();
        config.Board[BoardKeys.Input("USB MIDI Interface (2)")] = new BoardPosition { X = 40, Y = 120 };
        var loaded = HubConfig.FromJson(config.ToJson());
        var (key, pos) = Assert.Single(loaded.Board);
        Assert.True(BoardKeys.IsInput(key));
        Assert.Equal("USB MIDI Interface (2)", BoardKeys.Device(key));
        Assert.Equal(120, pos.Y);
        Assert.False(BoardKeys.IsInput(BoardKeys.Output("x")));
    }
}
