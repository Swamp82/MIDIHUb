namespace MidiHub.Core;

/// <summary>Things on a FLOW 8 input channel that can be set over USB MIDI. The value is the CC number.</summary>
public enum Flow8InputParam
{
    EqLow = 1,
    EqLowMid = 2,
    EqHiMid = 3,
    EqHigh = 4,
    Mute = 5,
    Solo = 6,
    Level = 7,
    Gain = 8,
    LowCut = 9,
    Pan = 10,
    Compressor = 11,
    Phantom = 12,
    SendMon1 = 14,
    SendMon2 = 15,
    SendFx1 = 16,
    SendFx2 = 17,
}

public enum Flow8Bus { Main, Mon1, Mon2, Fx1, Fx2 }

/// <summary>
/// Behringer FLOW 8 remote control over USB MIDI, as published in Behringer's MIDI implementation.
/// The mixer only listens: it never reports its settings back, so a panel can only show what was last sent.
/// Channels here are 0-based (MIDI channel 1 = 0). Messages are packed like midiOutShortMsg: status | d1 &lt;&lt; 8 | d2 &lt;&lt; 16.
/// </summary>
public static class Flow8
{
    /// <summary>Input channels 1–6 plus the USB/Bluetooth stereo return.</summary>
    public const int InputCount = 7;
    public const int UsbBtInput = 6;
    public const int Fx1SlotChannel = 13;
    public const int GlobalChannel = 15;

    public static readonly string[] InputNames = { "Ch 1", "Ch 2", "Ch 3", "Ch 4", "Ch 5/6", "Ch 7/8", "USB/BT" };
    public static readonly string[] EqBands = { "62", "125", "250", "500", "1k", "2k", "4k", "8k", "16k" };

    /// <summary>True for a MIDI port name that belongs to a FLOW 8.</summary>
    public static bool IsFlow8(string? portName)
    {
        return !string.IsNullOrEmpty(portName) &&
               System.Text.RegularExpressions.Regex.IsMatch(portName, @"\bFLOW[ _-]?8\b",
                   System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    public static int Cc(int channel, int cc, int value) =>
        0xB0 | (channel & 0x0F) | ((cc & 0x7F) << 8) | (Math.Clamp(value, 0, 127) << 16);

    public static int ProgramChange(int channel, int program) =>
        0xC0 | (channel & 0x0F) | ((program & 0x7F) << 8);

    // ---- input channels ------------------------------------------------------------------

    /// <summary>Whether input <paramref name="input"/> (0–6) has this control at all.</summary>
    public static bool Supports(int input, Flow8InputParam param) => param switch
    {
        Flow8InputParam.Phantom => input is 0 or 1,
        Flow8InputParam.Gain or Flow8InputParam.LowCut or Flow8InputParam.Compressor => input != UsbBtInput,
        _ => input is >= 0 and < InputCount,
    };

    /// <summary>Stereo inputs (5/6, 7/8, USB/BT) have balance instead of pan.</summary>
    public static bool IsStereo(int input) => input >= 4;

    public static int Input(int input, Flow8InputParam param, int value)
    {
        if (input is < 0 or >= InputCount) throw new ArgumentOutOfRangeException(nameof(input));
        if (param == Flow8InputParam.Compressor) value = Math.Min(value, 100);
        return Cc(input, (int)param, value);
    }

    public static int Switch(int input, Flow8InputParam param, bool on) => Input(input, param, on ? 127 : 0);

    // ---- buses ---------------------------------------------------------------------------

    public static int BusChannel(Flow8Bus bus) => 7 + (int)bus;
    public static bool HasBalance(Flow8Bus bus) => bus == Flow8Bus.Main;
    public static bool HasLimiterAndEq(Flow8Bus bus) => bus is Flow8Bus.Main or Flow8Bus.Mon1 or Flow8Bus.Mon2;

    public static int BusLevel(Flow8Bus bus, int value) => Cc(BusChannel(bus), 7, value);
    public static int BusLimiter(Flow8Bus bus, int value) => Cc(BusChannel(bus), 8, value);
    public static int BusBalance(int value) => Cc(BusChannel(Flow8Bus.Main), 10, value);

    /// <summary>9-band graphic EQ, band 0 (62 Hz) to 8 (16 kHz).</summary>
    public static int BusEq(Flow8Bus bus, int band, int value)
    {
        if (band is < 0 or > 8) throw new ArgumentOutOfRangeException(nameof(band));
        return Cc(BusChannel(bus), 11 + band, value);
    }

    // ---- effects and global --------------------------------------------------------------

    /// <summary>Effect preset 1–16 on FX slot 0 (FX 1) or 1 (FX 2).</summary>
    public static int FxPreset(int slot, int preset) => ProgramChange(Fx1SlotChannel + slot, Math.Clamp(preset, 1, 16));
    public static int FxParam1(int slot, int percent) => Cc(Fx1SlotChannel + slot, 1, Math.Clamp(percent, 0, 100));
    public static int FxParam2(int slot, bool valueB) => Cc(Fx1SlotChannel + slot, 2, valueB ? 127 : 0);

    /// <summary>Loads snapshot 1–15.</summary>
    public static int Snapshot(int number) =>
        number is >= 1 and <= 15 ? ProgramChange(GlobalChannel, number) : throw new ArgumentOutOfRangeException(nameof(number));

    /// <summary>Resets the whole mixer to its defaults.</summary>
    public static int ResetMixer() => ProgramChange(GlobalChannel, 16);

    public static int FxMute(bool mute) => Cc(GlobalChannel, 1, mute ? 127 : 0);

    /// <summary>One tap-tempo hit (note 0 on channel 16); the tempo is the time between hits.</summary>
    public static int TapTempo() => 0x90 | GlobalChannel | (0 << 8) | (127 << 16);

    // ---- what a value means, for display ---------------------------------------------------

    /// <summary>Fader and send values: 0 = off, 1–127 = −70 … +10 dB.</summary>
    public static string LevelText(int v) => v <= 0 ? "OFF" : Db(-70 + (v - 1) * 80.0 / 126);

    /// <summary>The CC value closest to 0 dB on a fader (unity gain).</summary>
    public static int UnityLevel => 1 + (int)Math.Round(70 * 126 / 80.0);

    /// <summary>EQ values: 64 = 0 dB, 0 = −15 dB, 127 = +15 dB.</summary>
    public static string EqText(int v) => Db(v <= 64 ? (v - 64) * 15.0 / 64 : (v - 64) * 15.0 / 63);

    public static string GainText(int v) => Db(-20 + v * 80.0 / 127);
    public static string LimiterText(int v) => Db(-30 + v * 30.0 / 127);
    public static string LowCutText(int v) => v <= 0 ? "OFF" : $"{20 + v * 580.0 / 127:0} Hz";
    public static string PercentText(int v) => $"{Math.Min(v, 100)}%";

    public static string PanText(int v)
    {
        if (v == 64) return "C";
        double amount = v < 64 ? (64 - v) / 64.0 : (v - 64) / 63.0;
        return $"{(v < 64 ? "L" : "R")}{amount * 100:0}";
    }

    private static string Db(double db) =>
        Math.Abs(db) < 0.05 ? "0 dB" : $"{(db > 0 ? "+" : "")}{db:0.#} dB";
}
