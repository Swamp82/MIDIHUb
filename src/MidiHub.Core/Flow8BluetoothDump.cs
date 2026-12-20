namespace MidiHub.Core;

/// <summary>
/// Rebuilds the FLOW 8's settings copy from Bluetooth notifications.
/// Asked for its settings, the mixer sends the same SysEx copy it sends over USB, cut into Bluetooth packets.
/// How each packet wraps its piece is not documented, so this tries the plausible wrappings (a few header
/// bytes, an optional checksum byte) and accepts the one that yields a valid copy: F0 … F7 with every byte in
/// between below 0x80, which a wrong cut almost never produces.
/// </summary>
public sealed class Flow8BluetoothDump
{
    /// <summary>Packet types that are known not to carry the copy (metering, echoes, identity, answers).</summary>
    private static readonly HashSet<byte> NotDump = new() { 0x22, 0x06, 0x35, 0x36, 0x25, 0x27, 0x39, 0x37, 0x4B };

    private readonly List<byte[]> _packets = new();
    private int _bytes;

    /// <summary>How the last copy was found (header bytes, trailer bytes), for the log.</summary>
    public (int Header, int Trailer)? LastFraming { get; private set; }

    public int PacketCount => _packets.Count;

    public void Clear()
    {
        _packets.Clear();
        _bytes = 0;
    }

    /// <summary>Adds one notification. Returns a complete settings copy as soon as one can be rebuilt.</summary>
    public byte[]? Add(byte[] packet)
    {
        if (packet.Length == 0 || NotDump.Contains(packet[0])) return null;
        _packets.Add(packet);
        _bytes += packet.Length;
        if (_bytes > 64 * 1024) Clear(); // something else is streaming; start over
        if (_bytes < Flow8Dump.MinimumLength || Array.IndexOf(packet, (byte)0xF7) < 0) return null;
        return TryAssemble();
    }

    /// <summary>The packets received so far, for a diagnostic log.</summary>
    public IReadOnlyList<byte[]> Packets => _packets;

    /// <summary>Size of the settings copy seen over USB. Wrapping bytes left in make it longer, cutting too much shorter.</summary>
    public const int ExpectedLength = 3068;

    private byte[]? TryAssemble()
    {
        // Packet headers are often valid SysEx bytes themselves, so several cuts can look valid; the right one
        // gives exactly the copy's known size. If none does (other firmware?), take the closest within 64 bytes;
        // a stray 0xF7 in a header or checksum can't end a copy early that way.
        (byte[] Dump, int Header, int Trailer)? best = null;
        for (int header = 0; header <= 6; header++)
        {
            for (int trailer = 0; trailer <= 1; trailer++)
            {
                var stream = new List<byte>(_bytes);
                foreach (var p in _packets)
                {
                    int length = p.Length - header - trailer;
                    if (length > 0) stream.AddRange(p.AsSpan(header, length).ToArray());
                }
                if (Find(stream) is not { } dump || Math.Abs(dump.Length - ExpectedLength) > 64) continue;
                if (best == null || Math.Abs(dump.Length - ExpectedLength) < Math.Abs(best.Value.Dump.Length - ExpectedLength))
                    best = (dump, header, trailer);
            }
        }
        if (best == null) return null;
        LastFraming = (best.Value.Header, best.Value.Trailer);
        Clear();
        return best.Value.Dump;
    }

    private static byte[]? Find(List<byte> s)
    {
        for (int start = 0; start + 5 < s.Count; start++)
        {
            if (s[start] != 0xF0 || s[start + 1] != 0x00 || s[start + 2] != 0x20 || s[start + 3] != 0x32 || s[start + 4] != 0x21)
                continue;
            for (int i = start + 1; i < s.Count; i++)
            {
                byte b = s[i];
                if (b == 0xF7)
                {
                    var dump = s.GetRange(start, i - start + 1).ToArray();
                    return Flow8Dump.IsDump(dump) ? dump : null;
                }
                if (b >= 0x80) break; // not valid SysEx with this wrapping
            }
        }
        return null;
    }

    // ---- control over Bluetooth --------------------------------------------------------------

    /// <summary>
    /// The Bluetooth command for a panel control, if known. Only the input faders (parameter 0x0F on strips
    /// 1–6) have been seen in the FLOW app's traffic so far.
    /// </summary>
    public static (byte Strip, byte Parameter)? CommandFor(string key)
    {
        var parts = key.Split(':');
        if (parts.Length != 3 || parts[0] != "cc" || !int.TryParse(parts[1], out var ch) || !int.TryParse(parts[2], out var cc))
            return null;
        if (cc == (int)Flow8InputParam.Level && ch is >= 0 and <= 5) return ((byte)(ch + 1), 0x0F);
        return null;
    }

    /// <summary>A parameter-change packet: 06 01 strip parameter value checksum.</summary>
    public static byte[] ParameterPacket(byte strip, byte parameter, byte value)
    {
        var p = new byte[] { 0x06, 0x01, strip, parameter, value, 0 };
        p[5] = (byte)(p[0] + p[1] + p[2] + p[3] + p[4]);
        return p;
    }
}

/// <summary>
/// Converts a panel value (0–127, the USB MIDI scale) into the Bluetooth fader byte (0–255), and learns the real
/// relation from read-backs: after a byte is sent, the next settings copy shows which panel value it gave.
/// The FLOW app's traffic only shows that 0 is the bottom and 255 the top; in between starts as a straight line.
/// </summary>
public sealed class Flow8LevelMap
{
    private readonly SortedDictionary<int, byte> _learned = new() { [0] = 0, [127] = 255 };

    public byte ToByte(int panel)
    {
        panel = Math.Clamp(panel, 0, 127);
        if (_learned.TryGetValue(panel, out var exact)) return exact;
        var below = _learned.Last(kv => kv.Key < panel);
        var above = _learned.First(kv => kv.Key > panel);
        double t = (panel - below.Key) / (double)(above.Key - below.Key);
        return (byte)Math.Round(below.Value + t * (above.Value - below.Value));
    }

    /// <summary>Records that sending <paramref name="sent"/> put the control at <paramref name="readBack"/>.</summary>
    public void Learn(byte sent, int readBack)
    {
        readBack = Math.Clamp(readBack, 0, 127);
        // Keep the map monotonic: drop points that contradict the new one (an older, misread sample).
        foreach (var key in _learned.Keys.ToList())
        {
            if (key == readBack || (key < readBack && _learned[key] > sent) || (key > readBack && _learned[key] < sent))
                _learned.Remove(key);
        }
        _learned[readBack] = sent;
        if (!_learned.ContainsKey(0)) _learned[0] = 0;
        if (!_learned.ContainsKey(127)) _learned[127] = 255;
    }
}
