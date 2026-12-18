using System.Runtime.InteropServices;

namespace MidiHub.Midi;

/// <summary>
/// An open MIDI input. Incoming messages arrive on a driver thread through the WinMM callback
/// and are passed straight to the handlers, so routing adds next to no latency.
/// </summary>
public sealed unsafe class MidiInputPort : IDisposable
{
    private const int SysExBufferCount = 8;
    private const int SysExBufferSize = 8192;
    private const int MaxSysExSize = 4 * 1024 * 1024;

    private readonly WinMM.MidiInProc _callback; // must stay referenced while the device is open
    private readonly List<IntPtr> _headers = new();
    private readonly List<byte> _sysex = new();
    private IntPtr _handle;
    private volatile bool _closing;

    public MidiInputPort(MidiDeviceInfo device)
    {
        Device = device;
        _callback = OnMidiIn;
    }

    public MidiDeviceInfo Device { get; }
    public string Name => Device.Name;

    /// <summary>Called on a driver thread for every short message (status | d1 &lt;&lt; 8 | d2 &lt;&lt; 16).</summary>
    public Action<MidiInputPort, int>? ShortReceived { get; set; }

    /// <summary>Called on a driver thread for every complete SysEx message (F0 … F7).</summary>
    public Action<MidiInputPort, byte[]>? SysExReceived { get; set; }

    /// <summary><see cref="Environment.TickCount64"/> of the last message, for the activity light.</summary>
    public long LastActivity;

    public void Open()
    {
        int err = WinMM.midiInOpen(out _handle, Device.Id, _callback, IntPtr.Zero, WinMM.CALLBACK_FUNCTION);
        if (err != 0)
        {
            _handle = IntPtr.Zero;
            throw new MidiException(WinMM.InError(err));
        }

        for (int i = 0; i < SysExBufferCount; i++)
        {
            var hdr = (WinMM.MIDIHDR*)NativeMemory.AllocZeroed((nuint)sizeof(WinMM.MIDIHDR));
            hdr->lpData = (IntPtr)NativeMemory.Alloc(SysExBufferSize);
            hdr->dwBufferLength = SysExBufferSize;
            WinMM.midiInPrepareHeader(_handle, hdr, sizeof(WinMM.MIDIHDR));
            WinMM.midiInAddBuffer(_handle, hdr, sizeof(WinMM.MIDIHDR));
            _headers.Add((IntPtr)hdr);
        }

        err = WinMM.midiInStart(_handle);
        if (err != 0)
        {
            Dispose();
            throw new MidiException(WinMM.InError(err));
        }
    }

    private void OnMidiIn(IntPtr h, int msg, IntPtr instance, IntPtr p1, IntPtr p2)
    {
        // An exception escaping into the driver thread would take the whole app down.
        try
        {
            switch (msg)
            {
                case WinMM.MIM_DATA:
                    if (_closing) return;
                    LastActivity = Environment.TickCount64;
                    ShortReceived?.Invoke(this, (int)(p1.ToInt64() & 0xFFFFFF));
                    break;

                case WinMM.MIM_LONGDATA:
                case WinMM.MIM_LONGERROR:
                {
                    var hdr = (WinMM.MIDIHDR*)p1;
                    if (_closing) return; // midiInReset is handing the buffers back; don't re-queue
                    int count = (int)hdr->dwBytesRecorded;
                    if (count > 0 && msg == WinMM.MIM_LONGDATA)
                        CollectSysEx(new ReadOnlySpan<byte>((void*)hdr->lpData, count));
                    hdr->dwBytesRecorded = 0;
                    WinMM.midiInAddBuffer(h, hdr, sizeof(WinMM.MIDIHDR));
                    break;
                }
            }
        }
        catch
        {
            // Swallow: never let an exception cross into native code.
        }
    }

    /// <summary>Large SysEx dumps arrive split over several buffers; join them until F7.</summary>
    private void CollectSysEx(ReadOnlySpan<byte> chunk)
    {
        LastActivity = Environment.TickCount64;
        if (chunk[0] == 0xF0) _sysex.Clear();      // a new message starts; drop any unfinished one
        else if (_sysex.Count == 0) return;         // continuation of something we never saw start

        foreach (var b in chunk) _sysex.Add(b);

        if (_sysex.Count > MaxSysExSize)
        {
            _sysex.Clear();
            return;
        }

        if (chunk[^1] == 0xF7)
        {
            var data = _sysex.ToArray();
            _sysex.Clear();
            SysExReceived?.Invoke(this, data);
        }
    }

    public void Dispose()
    {
        if (_handle == IntPtr.Zero) return;
        _closing = true;
        WinMM.midiInStop(_handle);
        WinMM.midiInReset(_handle); // returns all queued SysEx buffers
        foreach (var p in _headers)
        {
            var hdr = (WinMM.MIDIHDR*)p;
            WinMM.midiInUnprepareHeader(_handle, hdr, sizeof(WinMM.MIDIHDR));
            NativeMemory.Free((void*)hdr->lpData);
            NativeMemory.Free(hdr);
        }
        _headers.Clear();
        WinMM.midiInClose(_handle);
        _handle = IntPtr.Zero;
        ShortReceived = null;
        SysExReceived = null;
    }
}

public sealed class MidiException : Exception
{
    public MidiException(string message) : base(message) { }
}
