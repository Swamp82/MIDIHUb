using System.Runtime.InteropServices;

namespace MidiHub.Midi;

/// <summary>
/// Minimal P/Invoke layer over the Windows Multimedia MIDI API (winmm.dll).
/// Every class-compliant USB-MIDI keyboard and USB-MIDI adapter cable shows up here.
/// </summary>
internal static unsafe class WinMM
{
    public const int MMSYSERR_NOERROR = 0;
    public const int MIDIERR_STILLPLAYING = 65;

    public const int CALLBACK_NULL = 0x00000;
    public const int CALLBACK_FUNCTION = 0x30000;

    public const int MIM_OPEN = 0x3C1;
    public const int MIM_CLOSE = 0x3C2;
    public const int MIM_DATA = 0x3C3;
    public const int MIM_LONGDATA = 0x3C4;
    public const int MIM_ERROR = 0x3C5;
    public const int MIM_LONGERROR = 0x3C6;

    public const uint MHDR_DONE = 0x1;

    public delegate void MidiInProc(IntPtr hMidiIn, int wMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2);

    [StructLayout(LayoutKind.Sequential)]
    public struct MIDIHDR
    {
        public IntPtr lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags;
        public IntPtr lpNext;
        public IntPtr reserved;
        public uint dwOffset;
        public IntPtr dwReserved0, dwReserved1, dwReserved2, dwReserved3,
                      dwReserved4, dwReserved5, dwReserved6, dwReserved7;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MIDIINCAPS
    {
        public ushort wMid;
        public ushort wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szPname;
        public uint dwSupport;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MIDIOUTCAPS
    {
        public ushort wMid;
        public ushort wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szPname;
        public ushort wTechnology;
        public ushort wVoices;
        public ushort wNotes;
        public ushort wChannelMask;
        public uint dwSupport;
    }

    [DllImport("winmm.dll")] public static extern int midiInGetNumDevs();
    [DllImport("winmm.dll", EntryPoint = "midiInGetDevCapsW", CharSet = CharSet.Unicode)]
    public static extern int midiInGetDevCaps(UIntPtr uDeviceID, out MIDIINCAPS caps, int cbMidiInCaps);
    [DllImport("winmm.dll")] public static extern int midiInOpen(out IntPtr lphMidiIn, int uDeviceID, MidiInProc dwCallback, IntPtr dwInstance, int dwFlags);
    [DllImport("winmm.dll")] public static extern int midiInStart(IntPtr hMidiIn);
    [DllImport("winmm.dll")] public static extern int midiInStop(IntPtr hMidiIn);
    [DllImport("winmm.dll")] public static extern int midiInReset(IntPtr hMidiIn);
    [DllImport("winmm.dll")] public static extern int midiInClose(IntPtr hMidiIn);
    [DllImport("winmm.dll")] public static extern int midiInPrepareHeader(IntPtr hMidiIn, MIDIHDR* lpMidiInHdr, int cbMidiInHdr);
    [DllImport("winmm.dll")] public static extern int midiInUnprepareHeader(IntPtr hMidiIn, MIDIHDR* lpMidiInHdr, int cbMidiInHdr);
    [DllImport("winmm.dll")] public static extern int midiInAddBuffer(IntPtr hMidiIn, MIDIHDR* lpMidiInHdr, int cbMidiInHdr);
    [DllImport("winmm.dll", EntryPoint = "midiInGetErrorTextW", CharSet = CharSet.Unicode)]
    public static extern int midiInGetErrorText(int err, char* text, int cchText);

    [DllImport("winmm.dll")] public static extern int midiOutGetNumDevs();
    [DllImport("winmm.dll", EntryPoint = "midiOutGetDevCapsW", CharSet = CharSet.Unicode)]
    public static extern int midiOutGetDevCaps(UIntPtr uDeviceID, out MIDIOUTCAPS caps, int cbMidiOutCaps);
    [DllImport("winmm.dll")] public static extern int midiOutOpen(out IntPtr lphMidiOut, int uDeviceID, IntPtr dwCallback, IntPtr dwInstance, int dwFlags);
    [DllImport("winmm.dll")] public static extern int midiOutShortMsg(IntPtr hMidiOut, int dwMsg);
    [DllImport("winmm.dll")] public static extern int midiOutLongMsg(IntPtr hMidiOut, MIDIHDR* lpMidiOutHdr, int cbMidiOutHdr);
    [DllImport("winmm.dll")] public static extern int midiOutPrepareHeader(IntPtr hMidiOut, MIDIHDR* lpMidiOutHdr, int cbMidiOutHdr);
    [DllImport("winmm.dll")] public static extern int midiOutUnprepareHeader(IntPtr hMidiOut, MIDIHDR* lpMidiOutHdr, int cbMidiOutHdr);
    [DllImport("winmm.dll")] public static extern int midiOutReset(IntPtr hMidiOut);
    [DllImport("winmm.dll")] public static extern int midiOutClose(IntPtr hMidiOut);
    [DllImport("winmm.dll", EntryPoint = "midiOutGetErrorTextW", CharSet = CharSet.Unicode)]
    public static extern int midiOutGetErrorText(int err, char* text, int cchText);

    public static string InError(int code)
    {
        char* buf = stackalloc char[256];
        return midiInGetErrorText(code, buf, 256) == 0 ? new string(buf) : $"MIDI error {code}";
    }

    public static string OutError(int code)
    {
        char* buf = stackalloc char[256];
        return midiOutGetErrorText(code, buf, 256) == 0 ? new string(buf) : $"MIDI error {code}";
    }
}

/// <summary>A MIDI device as Windows currently lists it.</summary>
public sealed record MidiDeviceInfo(int Id, string Name, bool IsInput);

public static class MidiDevices
{
    public static List<MidiDeviceInfo> Inputs()
    {
        int count = WinMM.midiInGetNumDevs();
        var raw = new List<string>();
        for (int i = 0; i < count; i++)
        {
            raw.Add(WinMM.midiInGetDevCaps((UIntPtr)i, out var caps, Marshal.SizeOf<WinMM.MIDIINCAPS>()) == 0
                ? caps.szPname
                : $"Input {i + 1}");
        }
        var names = Core.DeviceNaming.MakeUnique(raw);
        return names.Select((n, i) => new MidiDeviceInfo(i, n, true)).ToList();
    }

    public static List<MidiDeviceInfo> Outputs()
    {
        int count = WinMM.midiOutGetNumDevs();
        var raw = new List<string>();
        for (int i = 0; i < count; i++)
        {
            raw.Add(WinMM.midiOutGetDevCaps((UIntPtr)i, out var caps, Marshal.SizeOf<WinMM.MIDIOUTCAPS>()) == 0
                ? caps.szPname
                : $"Output {i + 1}");
        }
        var names = Core.DeviceNaming.MakeUnique(raw);
        return names.Select((n, i) => new MidiDeviceInfo(i, n, false)).ToList();
    }
}
