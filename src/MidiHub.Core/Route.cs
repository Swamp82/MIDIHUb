using System.Text.Json.Serialization;

namespace MidiHub.Core;

/// <summary>Which kinds of MIDI messages a route lets through.</summary>
[Flags]
public enum MessageFilter
{
    None = 0,
    Notes = 1 << 0,
    PolyAftertouch = 1 << 1,
    ControlChange = 1 << 2,
    ProgramChange = 1 << 3,
    ChannelAftertouch = 1 << 4,
    PitchBend = 1 << 5,
    SysEx = 1 << 6,
    /// <summary>MIDI clock (F8).</summary>
    Clock = 1 << 7,
    /// <summary>Start / Continue / Stop, Song Position, Song Select.</summary>
    Transport = 1 << 8,
    /// <summary>Active Sensing (FE).</summary>
    ActiveSensing = 1 << 9,
    /// <summary>MTC quarter frame, Tune Request, System Reset.</summary>
    OtherSystem = 1 << 10,

    All = Notes | PolyAftertouch | ControlChange | ProgramChange | ChannelAftertouch | PitchBend
          | SysEx | Clock | Transport | ActiveSensing | OtherSystem,

    /// <summary>Everything except Active Sensing, which is only noise once several inputs are merged.</summary>
    Default = All & ~ActiveSensing,
}

/// <summary>
/// One connection from an input device to an output device, with optional
/// channel filtering/remapping, keyboard split range, transposition and velocity processing.
/// </summary>
public sealed class Route
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Optional label, e.g. "Lower split".</summary>
    public string Name { get; set; } = "";

    public bool Enabled { get; set; } = true;

    /// <summary>Input device name (as listed by Windows, made unique).</summary>
    public string Input { get; set; } = "";

    /// <summary>Output device name (as listed by Windows, made unique).</summary>
    public string Output { get; set; } = "";

    /// <summary>0 = all channels, 1-16 = only that channel.</summary>
    public int InputChannel { get; set; }

    /// <summary>0 = keep the incoming channel, 1-16 = send everything on that channel.</summary>
    public int OutputChannel { get; set; }

    /// <summary>Lowest note (0-127) that passes. Used for keyboard splits.</summary>
    public int LowNote { get; set; }

    /// <summary>Highest note (0-127) that passes.</summary>
    public int HighNote { get; set; } = 127;

    /// <summary>Semitones, -48 to +48.</summary>
    public int Transpose { get; set; }

    /// <summary>Velocity scaling in percent (1-200). 100 = unchanged.</summary>
    public int VelocityScale { get; set; } = 100;

    /// <summary>0 = off, 1-127 = every note-on uses this velocity.</summary>
    public int FixedVelocity { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public MessageFilter Pass { get; set; } = MessageFilter.Default;

    public Route Clone() => new()
    {
        Id = Guid.NewGuid(),
        Name = Name,
        Enabled = Enabled,
        Input = Input,
        Output = Output,
        InputChannel = InputChannel,
        OutputChannel = OutputChannel,
        LowNote = LowNote,
        HighNote = HighNote,
        Transpose = Transpose,
        VelocityScale = VelocityScale,
        FixedVelocity = FixedVelocity,
        Pass = Pass,
    };

    public void CopySettingsFrom(Route other)
    {
        Name = other.Name;
        Enabled = other.Enabled;
        Input = other.Input;
        Output = other.Output;
        InputChannel = other.InputChannel;
        OutputChannel = other.OutputChannel;
        LowNote = other.LowNote;
        HighNote = other.HighNote;
        Transpose = other.Transpose;
        VelocityScale = other.VelocityScale;
        FixedVelocity = other.FixedVelocity;
        Pass = other.Pass;
    }

    /// <summary>True when the route only connects the two ports and changes nothing.</summary>
    [JsonIgnore]
    public bool IsPlain =>
        InputChannel == 0 && OutputChannel == 0 && LowNote == 0 && HighNote == 127 &&
        Transpose == 0 && VelocityScale == 100 && FixedVelocity == 0 && Pass == MessageFilter.Default &&
        string.IsNullOrEmpty(Name);

    /// <summary>Short human-readable description of what the route changes.</summary>
    public string Describe()
    {
        var parts = new List<string>();
        parts.Add(InputChannel == 0 ? "all ch" : $"ch {InputChannel}");
        if (OutputChannel != 0) parts[0] += $" → ch {OutputChannel}";
        if (LowNote != 0 || HighNote != 127)
            parts.Add($"keys {MidiText.NoteName(LowNote)}–{MidiText.NoteName(HighNote)}");
        if (Transpose != 0) parts.Add($"transpose {Transpose:+0;-0}");
        if (FixedVelocity != 0) parts.Add($"vel = {FixedVelocity}");
        else if (VelocityScale != 100) parts.Add($"vel {VelocityScale}%");
        if (Pass != MessageFilter.Default)
        {
            var blocked = MessageFilter.All & ~Pass;
            parts.Add(Pass == MessageFilter.All ? "pass all" : "blocks " + MidiText.FilterNames(blocked));
        }
        return string.Join(", ", parts);
    }
}
