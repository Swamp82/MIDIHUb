using System.Text;

namespace MidiHub.Core;

/// <summary>Turns MIDI data into readable text for the monitor and the UI.</summary>
public static class MidiText
{
    private static readonly string[] Names = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };

    /// <summary>Note name using the common convention where note 60 is C4.</summary>
    public static string NoteName(int note)
    {
        if (note < 0 || note > 127) return note.ToString();
        return Names[note % 12] + (note / 12 - 1);
    }

    public static string Describe(int message)
    {
        int status = message & 0xFF;
        int d1 = (message >> 8) & 0x7F;
        int d2 = (message >> 16) & 0x7F;

        if (status >= 0xF0)
        {
            return status switch
            {
                0xF1 => $"MTC Quarter Frame  {d1}",
                0xF2 => $"Song Position  {d1 | (d2 << 7)}",
                0xF3 => $"Song Select  {d1}",
                0xF6 => "Tune Request",
                0xF8 => "Clock",
                0xFA => "Start",
                0xFB => "Continue",
                0xFC => "Stop",
                0xFE => "Active Sensing",
                0xFF => "System Reset",
                _ => $"System {status:X2}",
            };
        }
        if (status < 0x80) return $"Data {status:X2}";

        int ch = (status & 0x0F) + 1;
        return (status & 0xF0) switch
        {
            0x80 => $"Note Off       ch{ch,-2}  {NoteName(d1),-4} ({d1,3})  vel {d2}",
            0x90 when d2 == 0 => $"Note Off       ch{ch,-2}  {NoteName(d1),-4} ({d1,3})  vel 0",
            0x90 => $"Note On        ch{ch,-2}  {NoteName(d1),-4} ({d1,3})  vel {d2}",
            0xA0 => $"Poly AT        ch{ch,-2}  {NoteName(d1),-4} ({d1,3})  {d2}",
            0xB0 => $"Control Change ch{ch,-2}  CC {d1,-3} = {d2}{ControllerName(d1)}",
            0xC0 => $"Program Change ch{ch,-2}  {d1 + 1}",
            0xD0 => $"Channel AT     ch{ch,-2}  {d1}",
            0xE0 => $"Pitch Bend     ch{ch,-2}  {(d1 | (d2 << 7)) - 8192}",
            _ => $"{status:X2}",
        };
    }

    public static string DescribeSysEx(byte[] data)
    {
        var sb = new StringBuilder($"SysEx  {data.Length} bytes  ");
        int shown = Math.Min(data.Length, 16);
        for (int i = 0; i < shown; i++) sb.Append(data[i].ToString("X2")).Append(' ');
        if (data.Length > shown) sb.Append('…');
        return sb.ToString().TrimEnd();
    }

    /// <summary>Raw bytes of a short message as hex, e.g. "90 3C 64".</summary>
    public static string Hex(int message)
    {
        int status = message & 0xFF;
        int length = MessageLength(status);
        var sb = new StringBuilder(status.ToString("X2"));
        for (int i = 1; i < length; i++) sb.Append(' ').Append(((message >> (8 * i)) & 0xFF).ToString("X2"));
        return sb.ToString();
    }

    public static int MessageLength(int status)
    {
        if (status < 0xF0)
            return (status & 0xF0) is 0xC0 or 0xD0 ? 2 : 3;
        return status switch
        {
            0xF1 or 0xF3 => 2,
            0xF2 => 3,
            _ => 1,
        };
    }

    public static bool IsClockOrSensing(int message) => (message & 0xFF) is 0xF8 or 0xFE;

    public static string FilterNames(MessageFilter filter)
    {
        var names = new List<string>();
        foreach (var (flag, label) in FilterLabels)
            if ((filter & flag) != 0) names.Add(label);
        return string.Join(", ", names);
    }

    public static readonly (MessageFilter Flag, string Label)[] FilterLabels =
    {
        (MessageFilter.Notes, "Notes"),
        (MessageFilter.PolyAftertouch, "Poly aftertouch"),
        (MessageFilter.ControlChange, "Control change"),
        (MessageFilter.ProgramChange, "Program change"),
        (MessageFilter.ChannelAftertouch, "Channel aftertouch"),
        (MessageFilter.PitchBend, "Pitch bend"),
        (MessageFilter.SysEx, "SysEx"),
        (MessageFilter.Clock, "Clock"),
        (MessageFilter.Transport, "Start/Stop/Song position"),
        (MessageFilter.ActiveSensing, "Active sensing"),
        (MessageFilter.OtherSystem, "MTC/Tune request/Reset"),
    };

    private static string ControllerName(int cc) => cc switch
    {
        0 => "  (Bank MSB)",
        1 => "  (Mod wheel)",
        2 => "  (Breath)",
        4 => "  (Foot)",
        7 => "  (Volume)",
        10 => "  (Pan)",
        11 => "  (Expression)",
        32 => "  (Bank LSB)",
        64 => "  (Sustain)",
        65 => "  (Portamento)",
        66 => "  (Sostenuto)",
        67 => "  (Soft pedal)",
        120 => "  (All Sound Off)",
        121 => "  (Reset All Controllers)",
        123 => "  (All Notes Off)",
        _ => "",
    };
}
