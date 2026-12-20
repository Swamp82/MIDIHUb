namespace MidiHub.Core;

/// <summary>A feature of Music Hub that can be switched on or off in Settings.</summary>
/// <param name="Id">Stable key in config.json; never rename one that has shipped.</param>
public sealed record ModuleInfo(string Id, string Name, string Description, bool OnByDefault);

/// <summary>The modules Music Hub knows about. Add new ones here (and give them a page in the UI).</summary>
public static class HubModules
{
    public const string Midi = "midi";
    public const string Flow8 = "flow8";
    public const string Rc5 = "rc5";
    public const string Scenes = "scenes";
    public const string Clock = "clock";
    public const string CcMap = "ccmap";

    public static readonly IReadOnlyList<ModuleInfo> All = new[]
    {
        new ModuleInfo(Midi, "MIDI routing",
            "Connect keyboards, synths and USB-MIDI adapters on a patch board: routing, splits, transpose, monitor.", true),
        new ModuleInfo(Scenes, "Live scenes",
            "Save whole setups (wires, FLOW 8 snapshot, RC-5 memory) and switch with one click, a footswitch or a program change, with no stuck notes.", false),
        new ModuleInfo(Clock, "MIDI clock",
            "One tempo for every device: tap tempo, start/stop for all, or follow another device's clock and pass it on.", false),
        new ModuleInfo(CcMap, "CC mapping",
            "Turn a knob, fader or pedal into another controller on any device, with its range rescaled or inverted.", false),
        new ModuleInfo(Flow8, "Behringer FLOW 8",
            "Control a FLOW 8 mixer by USB (or Bluetooth): faders, EQ, sends, effects and snapshots, following the mixer.", false),
        new ModuleInfo(Rc5, "BOSS RC-5 Loop Station",
            "Big buttons for the RC-5's functions, memory select, start/stop and a MIDI clock with tap tempo; trigger them from a footswitch or keyboard.", false),
    };

    public static ModuleInfo? Find(string? id) => All.FirstOrDefault(m => m.Id == id);
}
