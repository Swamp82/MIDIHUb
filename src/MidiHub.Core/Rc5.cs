using System.Text.RegularExpressions;

namespace MidiHub.Core;

/// <summary>One on-screen pad of the RC-5 module: sends a control change the RC-5 maps to a function.</summary>
public sealed class Rc5Pad
{
    /// <summary>Controller number 80–87 (the numbers the RC-5 lets you assign under SETUP → CONTROL).</summary>
    public int Cc { get; set; } = 80;

    /// <summary>The function chosen for this CC on the RC-5 (shown on the pad as a reminder).</summary>
    public string Function { get; set; } = "";

    /// <summary>
    /// Optional MIDI message from any input that presses this pad, e.g. a footswitch: "input name|status|data1".
    /// </summary>
    public string? Trigger { get; set; }
}

/// <summary>
/// BOSS RC-5 Loop Station over MIDI (USB or its TRS MIDI jacks), per the RC-5 reference manual:
/// CC 80–87 trigger the functions set under SETUP → CONTROL; program changes select memories 1–99;
/// MIDI Start plays all tracks, Stop stops; with SYNC CLOCK = AUTO it follows incoming MIDI clock.
/// </summary>
public static class Rc5
{
    public const int FirstCc = 80;
    public const int LastCc = 87;
    public const int Memories = 99;
    public const int MinBpm = 40;
    public const int MaxBpm = 300;

    /// <summary>Function names offered by the RC-5's CC#80–87 FUNC setting (as shown on its display).</summary>
    public static readonly string[] Functions =
    {
        "TRK PLY/STP", "TRK STOP", "TRK UND/RED", "TRK CLEAR", "TRK REVERSE", "RHY STOP", "VAR.CHANGE",
    };

    /// <summary>The pads a new setup starts with; set the same functions on the RC-5.</summary>
    public static List<Rc5Pad> DefaultPads() => new()
    {
        new() { Cc = 80, Function = "TRK PLY/STP" },
        new() { Cc = 81, Function = "TRK STOP" },
        new() { Cc = 82, Function = "TRK UND/RED" },
        new() { Cc = 83, Function = "TRK CLEAR" },
        new() { Cc = 84, Function = "TRK REVERSE" },
        new() { Cc = 85, Function = "RHY STOP" },
        new() { Cc = 86, Function = "VAR.CHANGE" },
        new() { Cc = 87, Function = "" },
    };

    private static readonly Regex Name = new(@"\bRC-?5\b(?!0)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>True for an RC-5's MIDI port name (not an RC-505 or RC-500).</summary>
    public static bool IsRc5(string? portName) => !string.IsNullOrEmpty(portName) && Name.IsMatch(portName);

    public const int Start = 0xFA;
    public const int Stop = 0xFC;
    public const int Clock = 0xF8;

    /// <summary>A pad press: CC value 127 (and 0 on release, which some setups need).</summary>
    public static int Press(int channel, int cc, bool down) =>
        0xB0 | ((channel - 1) & 0x0F) | ((Math.Clamp(cc, 0, 127)) << 8) | ((down ? 127 : 0) << 16);

    /// <summary>
    /// Selects memory 1–99. <paramref name="firstProgram"/> is the program number sent for memory 1:
    /// 0 (Roland's usual "PC 1" on the wire) or 1.
    /// </summary>
    public static int Memory(int channel, int memory, int firstProgram) =>
        0xC0 | ((channel - 1) & 0x0F) | (Math.Clamp(Math.Clamp(memory, 1, Memories) - 1 + firstProgram, 0, 127) << 8);

    /// <summary>The memory a received program change means, or null if out of range.</summary>
    public static int? MemoryOf(int message, int firstProgram)
    {
        int memory = ((message >> 8) & 0x7F) - firstProgram + 1;
        return memory is >= 1 and <= Memories ? memory : null;
    }

    /// <summary>Time between MIDI clock ticks (24 per beat).</summary>
    public static double TickMilliseconds(double bpm) => 60000.0 / (Math.Clamp(bpm, MinBpm, MaxBpm) * 24);

    /// <summary>Tempo from the average time between received clock ticks.</summary>
    public static double BpmFromTick(double tickMilliseconds) => tickMilliseconds <= 0 ? 0 : 60000.0 / (tickMilliseconds * 24);

    /// <summary>Tempo from tap times (seconds), using the average gap of the last taps; null until two taps.</summary>
    public static double? BpmFromTaps(IReadOnlyList<double> tapSeconds)
    {
        if (tapSeconds.Count < 2) return null;
        double gap = (tapSeconds[^1] - tapSeconds[0]) / (tapSeconds.Count - 1);
        return gap <= 0 ? null : Math.Clamp(60 / gap, MinBpm, MaxBpm);
    }

    /// <summary>A footswitch/key trigger key: "input|status|data1" (status with channel; note on/off both count as the note).</summary>
    public static string TriggerOf(string input, int message)
    {
        int status = message & 0xFF;
        if ((status & 0xF0) == 0x80) status = 0x90 | (status & 0x0F);
        return $"{input}|{status:X2}|{(message >> 8) & 0x7F}";
    }

    /// <summary>
    /// Whether a received message should press a pad: a note-on (velocity &gt; 0), or a CC/footswitch going on (value ≥ 64).
    /// </summary>
    public static bool IsPress(int message)
    {
        int type = message & 0xF0, value = (message >> 16) & 0x7F;
        return (type == 0x90 && value > 0) || (type == 0xB0 && value >= 64) || type == 0xC0;
    }
}
