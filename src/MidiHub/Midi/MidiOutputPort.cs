using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using MidiHub.Core;

namespace MidiHub.Midi;

/// <summary>
/// An open MIDI output. Short messages are sent immediately from whichever thread routes them;
/// SysEx goes through a small background queue so a large dump never stalls the input callbacks.
/// </summary>
public sealed unsafe class MidiOutputPort : IMidiOutputSink, IDisposable
{
    private readonly object _lock = new();
    private readonly BlockingCollection<byte[]> _sysexQueue = new(boundedCapacity: 256);
    private Thread? _sysexThread;
    private IntPtr _handle;

    public MidiOutputPort(MidiDeviceInfo device) => Device = device;

    public MidiDeviceInfo Device { get; }
    public string Name => Device.Name;

    public long LastActivity;

    /// <summary>Called after every short message the driver accepted (for the monitor).</summary>
    public Action<MidiOutputPort, int>? Sent { get; set; }

    /// <summary>The last error Windows returned when sending, or null if sending works.</summary>
    public volatile string? LastError;

    public void Open()
    {
        int err = WinMM.midiOutOpen(out _handle, Device.Id, IntPtr.Zero, IntPtr.Zero, WinMM.CALLBACK_NULL);
        if (err != 0)
        {
            _handle = IntPtr.Zero;
            throw new MidiException(WinMM.OutError(err));
        }
        _sysexThread = new Thread(SysExLoop) { IsBackground = true, Name = "SysEx → " + Name };
        _sysexThread.Start();
    }

    public void SendShort(int message)
    {
        int err;
        lock (_lock)
        {
            if (_handle == IntPtr.Zero) return;
            err = WinMM.midiOutShortMsg(_handle, message);
        }
        if (err != 0)
        {
            LastError = WinMM.OutError(err);
            return;
        }
        LastError = null;
        LastActivity = Environment.TickCount64;
        Sent?.Invoke(this, message);
    }

    public void SendSysEx(byte[] data)
    {
        if (data.Length < 2) return;
        // If the queue is full (a flood of SysEx), drop rather than block the input thread.
        _sysexQueue.TryAdd(data);
    }

    private void SysExLoop()
    {
        try
        {
            foreach (var data in _sysexQueue.GetConsumingEnumerable())
                SendLong(data);
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    private void SendLong(byte[] data)
    {
        var hdr = (WinMM.MIDIHDR*)NativeMemory.AllocZeroed((nuint)sizeof(WinMM.MIDIHDR));
        hdr->lpData = (IntPtr)NativeMemory.Alloc((nuint)data.Length);
        Marshal.Copy(data, 0, hdr->lpData, data.Length);
        hdr->dwBufferLength = (uint)data.Length;
        hdr->dwBytesRecorded = (uint)data.Length;

        bool canFree = true;
        try
        {
            // Hold the lock for the whole transfer so no other message lands in the middle of the SysEx.
            lock (_lock)
            {
                if (_handle == IntPtr.Zero) return;
                if (WinMM.midiOutPrepareHeader(_handle, hdr, sizeof(WinMM.MIDIHDR)) != 0) return;
                int sendErr = WinMM.midiOutLongMsg(_handle, hdr, sizeof(WinMM.MIDIHDR));
                if (sendErr != 0) LastError = "SysEx: " + WinMM.OutError(sendErr);
                if (sendErr == 0)
                {
                    // MIDI runs at ~3125 bytes/s; allow that plus a generous margin.
                    long deadline = Environment.TickCount64 + 2000 + data.Length / 2;
                    while ((hdr->dwFlags & WinMM.MHDR_DONE) == 0 && Environment.TickCount64 < deadline)
                        Thread.Sleep(1);
                }
                canFree = false;
                for (int tries = 0; tries < 200; tries++)
                {
                    if (WinMM.midiOutUnprepareHeader(_handle, hdr, sizeof(WinMM.MIDIHDR)) != WinMM.MIDIERR_STILLPLAYING)
                    {
                        canFree = true;
                        break;
                    }
                    WinMM.midiOutReset(_handle); // give up on a transfer the driver never finished
                    Thread.Sleep(5);
                }
            }
            LastActivity = Environment.TickCount64;
        }
        finally
        {
            // If the driver still owns the buffer, leaking it is safer than freeing memory it may write to.
            if (canFree)
            {
                NativeMemory.Free((void*)hdr->lpData);
                NativeMemory.Free(hdr);
            }
        }
    }

    public void Dispose()
    {
        _sysexQueue.CompleteAdding();
        _sysexThread?.Join(3000);
        lock (_lock)
        {
            if (_handle == IntPtr.Zero) return;
            WinMM.midiOutReset(_handle);
            WinMM.midiOutClose(_handle);
            _handle = IntPtr.Zero;
        }
    }
}
