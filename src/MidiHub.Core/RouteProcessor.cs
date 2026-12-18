namespace MidiHub.Core;

/// <summary>
/// Applies a <see cref="Route"/>'s settings to incoming MIDI messages.
///
/// Short messages use the Windows (WinMM) packing: status | data1 &lt;&lt; 8 | data2 &lt;&lt; 16.
///
/// The processor remembers which output note every held key was sent as, so a
/// note-off always releases the note that was actually played, even if the
/// transpose, split or channel settings changed while the key was down.
/// That prevents stuck notes.
/// </summary>
public sealed class RouteProcessor
{
    /// <summary>Up to this many messages can come out of one input message.</summary>
    public const int MaxOutput = 2;

    // Index = inputChannel * 128 + inputNote. Value = outChannel * 128 + outNote + 1, 0 = not held.
    private readonly int[] _held = new int[16 * 128];
    private readonly object _heldLock = new();

    public RouteProcessor(Route route) => Route = route;

    public Route Route { get; }

    /// <summary>
    /// Processes one short message. Writes the resulting messages into <paramref name="output"/>
    /// (which must hold at least <see cref="MaxOutput"/> entries) and returns how many there are.
    /// </summary>
    public int Process(int message, Span<int> output)
    {
        var r = Route;
        int status = message & 0xFF;
        if (status < 0x80) return 0;

        if (status >= 0xF0)
        {
            if (status == 0xF0 || status == 0xF7) return 0; // SysEx is handled separately
            var kind = SystemKind(status);
            if (kind == MessageFilter.None || (r.Pass & kind) == 0) return 0;
            output[0] = message & 0x7F7FFF; // keep data bytes (Song Position, Song Select, MTC)
            return 1;
        }

        int type = status & 0xF0;
        int ch = status & 0x0F;
        int d1 = (message >> 8) & 0x7F;
        int d2 = (message >> 16) & 0x7F;

        bool isNoteOff = type == 0x80 || (type == 0x90 && d2 == 0);

        // Release a note we played earlier, whatever the current settings say.
        if (isNoteOff)
        {
            int held;
            lock (_heldLock)
            {
                held = _held[ch * 128 + d1];
                _held[ch * 128 + d1] = 0;
            }
            if (held != 0)
            {
                held--;
                output[0] = type | (held >> 7) | ((held & 0x7F) << 8) | (d2 << 16);
                return 1;
            }
        }

        if (r.InputChannel != 0 && ch != r.InputChannel - 1) return 0;
        int outCh = r.OutputChannel == 0 ? ch : r.OutputChannel - 1;

        switch (type)
        {
            case 0x80:
            case 0x90:
            {
                if ((r.Pass & MessageFilter.Notes) == 0) return 0;
                if (d1 < r.LowNote || d1 > r.HighNote) return 0;
                int note = d1 + r.Transpose;
                if (note < 0 || note > 127) return 0;

                if (isNoteOff)
                {
                    // Note-off for a key we never saw go down (e.g. route was created mid-note): pass it on.
                    output[0] = type | outCh | (note << 8) | (d2 << 16);
                    return 1;
                }

                int velocity = r.FixedVelocity > 0
                    ? Math.Min(r.FixedVelocity, 127)
                    : Math.Clamp((d2 * r.VelocityScale + 50) / 100, 1, 127);

                int count = 0;
                int previous;
                lock (_heldLock)
                {
                    previous = _held[ch * 128 + d1];
                    _held[ch * 128 + d1] = outCh * 128 + note + 1;
                }
                if (previous != 0 && previous != outCh * 128 + note + 1)
                {
                    // Retriggered with different settings: release the old note first.
                    previous--;
                    output[count++] = 0x80 | (previous >> 7) | ((previous & 0x7F) << 8) | (64 << 16);
                }
                output[count++] = 0x90 | outCh | (note << 8) | (velocity << 16);
                return count;
            }

            case 0xA0:
            {
                if ((r.Pass & MessageFilter.PolyAftertouch) == 0) return 0;
                int held;
                lock (_heldLock) held = _held[ch * 128 + d1];
                int note, c;
                if (held != 0)
                {
                    held--;
                    c = held >> 7;
                    note = held & 0x7F;
                }
                else
                {
                    if (d1 < r.LowNote || d1 > r.HighNote) return 0;
                    note = d1 + r.Transpose;
                    if (note < 0 || note > 127) return 0;
                    c = outCh;
                }
                output[0] = 0xA0 | c | (note << 8) | (d2 << 16);
                return 1;
            }

            case 0xB0:
                if ((r.Pass & MessageFilter.ControlChange) == 0) return 0;
                break;
            case 0xC0:
                if ((r.Pass & MessageFilter.ProgramChange) == 0) return 0;
                break;
            case 0xD0:
                if ((r.Pass & MessageFilter.ChannelAftertouch) == 0) return 0;
                break;
            case 0xE0:
                if ((r.Pass & MessageFilter.PitchBend) == 0) return 0;
                break;
        }

        output[0] = (message & 0x7F7F00) | type | outCh;
        return 1;
    }

    /// <summary>True when this route forwards a complete SysEx message.</summary>
    public bool PassesSysEx => (Route.Pass & MessageFilter.SysEx) != 0;

    /// <summary>Returns note-offs for every note this route is holding, and forgets them.</summary>
    public List<int> ReleaseAll()
    {
        var result = new List<int>();
        lock (_heldLock)
        {
            for (int i = 0; i < _held.Length; i++)
            {
                int held = _held[i];
                if (held == 0) continue;
                _held[i] = 0;
                held--;
                result.Add(0x80 | (held >> 7) | ((held & 0x7F) << 8) | (64 << 16));
            }
        }
        return result;
    }

    /// <summary>Number of notes currently held through this route.</summary>
    public int HeldCount
    {
        get
        {
            lock (_heldLock) return _held.Count(h => h != 0);
        }
    }

    internal static MessageFilter SystemKind(int status) => status switch
    {
        0xF8 => MessageFilter.Clock,
        0xFA or 0xFB or 0xFC or 0xF2 or 0xF3 => MessageFilter.Transport,
        0xFE => MessageFilter.ActiveSensing,
        0xF1 or 0xF6 or 0xFF => MessageFilter.OtherSystem,
        _ => MessageFilter.None, // F4, F5, F9, FD are undefined
    };
}
