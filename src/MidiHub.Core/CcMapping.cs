namespace MidiHub.Core;

/// <summary>
/// One CC mapping: a controller (knob, fader, pedal) on an input becomes another controller on an output,
/// with its range rescaled and optionally inverted. E.g. SMK-37 knob CC 74 → FLOW 8 channel 1 fader (CC 7).
/// </summary>
public sealed class CcMap
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public bool Enabled { get; set; } = true;
    public string Name { get; set; } = "";

    /// <summary>The input it listens to, or null for any input.</summary>
    public string? Input { get; set; }

    /// <summary>Input channel 1–16, or 0 for any.</summary>
    public int InChannel { get; set; }

    public int InCc { get; set; } = 1;
    public string Output { get; set; } = "";
    public int OutChannel { get; set; } = 1;
    public int OutCc { get; set; } = 1;

    public int InMin { get; set; }
    public int InMax { get; set; } = 127;
    public int OutMin { get; set; }
    public int OutMax { get; set; } = 127;
    public bool Invert { get; set; }

    public CcMap Copy() => (CcMap)MemberwiseClone();

    public void Normalize()
    {
        Name ??= "";
        Output ??= "";
        if (string.IsNullOrEmpty(Input)) Input = null;
        InChannel = Math.Clamp(InChannel, 0, 16);
        OutChannel = Math.Clamp(OutChannel, 1, 16);
        InCc = Math.Clamp(InCc, 0, 127);
        OutCc = Math.Clamp(OutCc, 0, 127);
        InMin = Math.Clamp(InMin, 0, 127);
        InMax = Math.Clamp(InMax, 0, 127);
        OutMin = Math.Clamp(OutMin, 0, 127);
        OutMax = Math.Clamp(OutMax, 0, 127);
        if (InMin > InMax) (InMin, InMax) = (InMax, InMin);
    }
}

public static class CcMapping
{
    /// <summary>
    /// The value to send for an incoming value: clamped into the input range, scaled to the output range
    /// (which may run backwards, e.g. 127→0), then flipped if <see cref="CcMap.Invert"/> is on.
    /// </summary>
    public static int Scale(CcMap map, int value)
    {
        double t = map.InMax == map.InMin
            ? (value >= map.InMax ? 1 : 0)
            : (Math.Clamp(value, map.InMin, map.InMax) - map.InMin) / (double)(map.InMax - map.InMin);
        if (map.Invert) t = 1 - t;
        return Math.Clamp((int)Math.Round(map.OutMin + t * (map.OutMax - map.OutMin), MidpointRounding.AwayFromZero), 0, 127);
    }

    /// <summary>Whether a message from <paramref name="input"/> is the controller this mapping listens to.</summary>
    public static bool Matches(CcMap map, string input, int message) =>
        map.Enabled
        && (message & 0xF0) == 0xB0
        && ((message >> 8) & 0x7F) == map.InCc
        && (map.InChannel == 0 || (message & 0x0F) == map.InChannel - 1)
        && (map.Input == null || map.Input == input);

    /// <summary>The message to send for a matching incoming controller message.</summary>
    public static int Translate(CcMap map, int message) =>
        0xB0 | (map.OutChannel - 1) | (map.OutCc << 8) | (Scale(map, (message >> 16) & 0x7F) << 16);

    /// <summary>Ready-made FLOW 8 targets (channel, CC, output range) for the mapping editor.</summary>
    public static IReadOnlyList<(string Name, int Channel, int Cc, int Max)> Flow8Targets { get; } = BuildFlow8Targets();

    private static List<(string, int, int, int)> BuildFlow8Targets()
    {
        var list = new List<(string, int, int, int)>();
        for (int i = 0; i < Flow8.InputNames.Length; i++)
        {
            string ch = Flow8.InputNames[i];
            list.Add(($"{ch} fader", i + 1, 7, 127));
            list.Add(($"{ch} mute", i + 1, 5, 127));
            list.Add(($"{ch} pan / balance", i + 1, 10, 127));
            list.Add(($"{ch} send FX 1", i + 1, 16, 127));
            list.Add(($"{ch} send FX 2", i + 1, 17, 127));
            list.Add(($"{ch} send Mon 1", i + 1, 14, 127));
            list.Add(($"{ch} send Mon 2", i + 1, 15, 127));
        }
        list.Add(("Main level", 8, 7, 127));
        list.Add(("Monitor 1 level", 9, 7, 127));
        list.Add(("Monitor 2 level", 10, 7, 127));
        list.Add(("FX 1 return level", 11, 7, 127));
        list.Add(("FX 2 return level", 12, 7, 127));
        list.Add(("FX 1 parameter 1", 14, 1, 100));
        list.Add(("FX 2 parameter 1", 15, 1, 100));
        return list;
    }
}

/// <summary>
/// The live mapping table, read on the MIDI input thread. <see cref="Update"/> swaps in copies of the maps,
/// each with its output already resolved, so editing them in the UI never races with incoming MIDI.
/// </summary>
public sealed class CcMapper
{
    private sealed record Entry(CcMap Map, Action<int> Send);

    private volatile Entry[] _entries = Array.Empty<Entry>();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, (int In, int Out, long When)> _last = new();

    /// <summary>
    /// Installs the maps. <paramref name="resolveOutput"/> gives the sender of an open output, or null if it
    /// isn't connected (that map then does nothing until the next update).
    /// </summary>
    public void Update(IEnumerable<CcMap> maps, Func<string, Action<int>?> resolveOutput)
    {
        var entries = new List<Entry>();
        foreach (var map in maps)
        {
            if (!map.Enabled || map.Output.Length == 0) continue;
            if (resolveOutput(map.Output) is { } send) entries.Add(new Entry(map.Copy(), send));
        }
        _entries = entries.ToArray();
    }

    /// <summary>Sends what every mapping a message triggers. Returns how many messages were sent.</summary>
    public int Process(string input, int message)
    {
        var entries = _entries;
        if (entries.Length == 0 || (message & 0xF0) != 0xB0) return 0;
        int count = 0;
        foreach (var e in entries)
        {
            if (!CcMapping.Matches(e.Map, input, message)) continue;
            int output = CcMapping.Translate(e.Map, message);
            e.Send(output);
            _last[e.Map.Id] = ((message >> 16) & 0x7F, (output >> 16) & 0x7F, Environment.TickCount64);
            count++;
        }
        return count;
    }

    /// <summary>The last value in and out of a mapping, and when (Environment.TickCount64), if it has fired.</summary>
    public (int In, int Out, long When)? Last(Guid id) => _last.TryGetValue(id, out var v) ? v : null;
}
