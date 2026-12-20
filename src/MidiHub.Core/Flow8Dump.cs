namespace MidiHub.Core;

/// <summary>How a value in the FLOW 8's settings copy is turned into the panel's 0–127 control value.</summary>
public enum Flow8Value
{
    /// <summary>dB, −144 (off) … +10; faders and sends.</summary>
    Level,
    /// <summary>dB, −20 … +60.</summary>
    Gain,
    /// <summary>−1 (left) … +1 (right).</summary>
    Pan,
    /// <summary>0 … 1, shown as 0–100 %.</summary>
    Compressor,
    /// <summary>dB, −15 … +15.</summary>
    Eq,
    /// <summary>dB, −30 … 0.</summary>
    Limiter,
}

/// <summary>
/// Reads the FLOW 8's settings copy ("state dump"): a ~3 KB SysEx message the mixer sends on its USB MIDI
/// port when asked over Bluetooth. Values are 32-bit floats whose top bits are moved into separate
/// "MSB" bytes (SysEx data bytes can't have bit 7 set).
/// The byte positions were measured on a real mixer by the flow-8-midi project (abelroes/flow-8-midi);
/// they are not published by Behringer and some may be wrong, so the panel double-checks them
/// (see <see cref="Matches"/>).
/// </summary>
public static class Flow8Dump
{
    public const int MinimumLength = 2000;

    private readonly record struct FloatAt(string Key, Flow8Value Kind, int Msb, int D0, int B0, int D1, int B1, int D2, int B2, int D3, int B3);

    private static FloatAt F(string key, Flow8Value kind, int msb, int d0, int b0, int d1, int b1, int d2, int b2, int d3, int b3) =>
        new(key, kind, msb, d0, b0, d1, b1, d2, b2, d3, b3);

    // Panel keys: "cc:<channel>:<cc number>" (see Flow8Panel). Inputs are channels 0–6, buses 7–11.
    private static readonly FloatAt[] Floats =
    {
        F("cc:0:7", Flow8Value.Level, 0x0067, 0x0068, 0, 0x0069, 1, 0x006A, 2, 0x006B, 3),
        F("cc:1:7", Flow8Value.Level, 0x00B4, 0x00B2, 3, 0x00B3, 2, 0x00B5, 0, 0x00B6, 1),
        F("cc:2:7", Flow8Value.Level, 0x00FA, 0x00FD, 2, 0x00FE, 3, 0x00FF, 4, 0x0100, 5),
        F("cc:3:7", Flow8Value.Level, 0x0147, 0x0148, 0, 0x0149, 1, 0x014A, 2, 0x014B, 3),
        F("cc:4:7", Flow8Value.Level, 0x0194, 0x0192, 3, 0x0193, 2, 0x0195, 0, 0x0196, 1),
        F("cc:5:7", Flow8Value.Level, 0x01DA, 0x01DD, 2, 0x01DE, 3, 0x01DF, 4, 0x01E0, 5),
        F("cc:6:7", Flow8Value.Level, 0x0227, 0x0228, 0, 0x0229, 1, 0x022A, 2, 0x022B, 3),
        F("cc:0:8", Flow8Value.Gain, 0x0739, 0x0736, 4, 0x073A, 0, 0x073B, 1, 0x073C, 2),
        F("cc:1:8", Flow8Value.Gain, 0x077A, 0x077B, 0, 0x077C, 1, 0x077D, 2, 0x077E, 3),
        F("cc:2:8", Flow8Value.Gain, 0x07BD, 0x07BB, 3, 0x07BC, 2, 0x07BE, 0, 0x07BF, 1),
        F("cc:3:8", Flow8Value.Gain, 0x07FD, 0x07FA, 4, 0x07FE, 0, 0x07FF, 1, 0x0800, 2),
        F("cc:4:8", Flow8Value.Gain, 0x083E, 0x083F, 0, 0x0840, 1, 0x0841, 2, 0x0842, 3),
        F("cc:5:8", Flow8Value.Gain, 0x0881, 0x087F, 3, 0x0880, 2, 0x0882, 0, 0x0883, 1),
        F("cc:0:10", Flow8Value.Pan, 0x0506, 0x0501, 6, 0x0502, 5, 0x0503, 4, 0x0508, 1),
        F("cc:1:10", Flow8Value.Pan, 0x0506, 0x0504, 3, 0x0505, 2, 0x0507, 0, 0x050C, 5),
        F("cc:2:10", Flow8Value.Pan, 0x050C, 0x050A, 3, 0x050B, 2, 0x050D, 0, 0x0511, 4),
        F("cc:3:10", Flow8Value.Pan, 0x0514, 0x050F, 6, 0x0510, 5, 0x0511, 4, 0x0516, 1),
        F("cc:4:10", Flow8Value.Pan, 0x0514, 0x0512, 3, 0x0513, 2, 0x0515, 0, 0x051A, 5),
        F("cc:5:10", Flow8Value.Pan, 0x051A, 0x0518, 3, 0x0519, 2, 0x051B, 0, 0x051F, 4),
        F("cc:6:10", Flow8Value.Pan, 0x0522, 0x051D, 6, 0x051E, 5, 0x051F, 4, 0x0524, 1),
        F("cc:0:11", Flow8Value.Compressor, 0x073D, 0x073E, 0, 0x073F, 1, 0x0740, 2, 0x0741, 3),
        F("cc:1:11", Flow8Value.Compressor, 0x077C, 0x077F, 2, 0x0780, 3, 0x0781, 4, 0x0782, 5),
        F("cc:2:11", Flow8Value.Compressor, 0x07C0, 0x07C1, 0, 0x07C2, 1, 0x07C3, 2, 0x07C4, 3),
        F("cc:3:11", Flow8Value.Compressor, 0x0801, 0x0802, 0, 0x0803, 1, 0x0804, 2, 0x0805, 3),
        F("cc:4:11", Flow8Value.Compressor, 0x0840, 0x0843, 2, 0x0844, 3, 0x0845, 4, 0x0846, 5),
        F("cc:5:11", Flow8Value.Compressor, 0x0884, 0x0885, 0, 0x0886, 1, 0x0887, 2, 0x0888, 3),
        F("cc:0:1", Flow8Value.Eq, 0x0744, 0x0742, 3, 0x0743, 2, 0x0749, 4, 0x074A, 5),
        F("cc:1:1", Flow8Value.Eq, 0x078A, 0x0785, 6, 0x0786, 5, 0x078B, 0, 0x078C, 1),
        F("cc:2:1", Flow8Value.Eq, 0x07C9, 0x07C5, 5, 0x07C6, 4, 0x07CC, 2, 0x07CD, 3),
        F("cc:3:1", Flow8Value.Eq, 0x0808, 0x0806, 3, 0x0807, 2, 0x080D, 4, 0x080E, 5),
        F("cc:4:1", Flow8Value.Eq, 0x084E, 0x0849, 6, 0x084A, 5, 0x084F, 0, 0x0850, 1),
        F("cc:5:1", Flow8Value.Eq, 0x088D, 0x0889, 5, 0x088A, 4, 0x0890, 2, 0x0891, 3),
        F("cc:6:1", Flow8Value.Eq, 0x08CC, 0x08CA, 3, 0x08CB, 2, 0x08D1, 4, 0x08D2, 5),
        F("cc:0:2", Flow8Value.Eq, 0x074B, 0x0747, 5, 0x0748, 4, 0x074E, 2, 0x074F, 3),
        F("cc:1:2", Flow8Value.Eq, 0x078A, 0x0788, 3, 0x0789, 2, 0x078F, 4, 0x0790, 5),
        F("cc:2:2", Flow8Value.Eq, 0x07D0, 0x07CB, 6, 0x07CC, 5, 0x07D1, 0, 0x07D2, 1),
        F("cc:3:2", Flow8Value.Eq, 0x080F, 0x080B, 5, 0x080C, 4, 0x0812, 2, 0x0813, 3),
        F("cc:4:2", Flow8Value.Eq, 0x084E, 0x084C, 3, 0x084D, 2, 0x0853, 4, 0x0854, 5),
        F("cc:5:2", Flow8Value.Eq, 0x0894, 0x088F, 6, 0x0890, 5, 0x0895, 0, 0x0896, 1),
        F("cc:6:2", Flow8Value.Eq, 0x08D3, 0x08CF, 5, 0x08D0, 4, 0x08D6, 2, 0x08D7, 3),
        F("cc:0:3", Flow8Value.Eq, 0x0752, 0x074D, 6, 0x074E, 5, 0x0753, 0, 0x0754, 1),
        F("cc:1:3", Flow8Value.Eq, 0x0791, 0x078D, 5, 0x078E, 4, 0x0794, 2, 0x0795, 3),
        F("cc:2:3", Flow8Value.Eq, 0x07D0, 0x07CE, 3, 0x07CF, 2, 0x07D5, 4, 0x07D6, 5),
        F("cc:3:3", Flow8Value.Eq, 0x0816, 0x0811, 6, 0x0812, 5, 0x0817, 0, 0x0818, 1),
        F("cc:4:3", Flow8Value.Eq, 0x0855, 0x0851, 5, 0x0852, 4, 0x0858, 2, 0x0859, 3),
        F("cc:5:3", Flow8Value.Eq, 0x0894, 0x0892, 3, 0x0893, 2, 0x0899, 4, 0x089A, 5),
        F("cc:6:3", Flow8Value.Eq, 0x08DA, 0x08D5, 6, 0x08D6, 5, 0x08DB, 0, 0x08DC, 1),
        F("cc:0:4", Flow8Value.Eq, 0x0752, 0x0750, 3, 0x0751, 2, 0x0757, 4, 0x0758, 5),
        F("cc:1:4", Flow8Value.Eq, 0x0798, 0x0793, 6, 0x0794, 5, 0x0799, 0, 0x079A, 1),
        F("cc:2:4", Flow8Value.Eq, 0x07D7, 0x07D3, 5, 0x07D4, 4, 0x07DA, 2, 0x07DB, 3),
        F("cc:3:4", Flow8Value.Eq, 0x0816, 0x0814, 3, 0x0815, 2, 0x081B, 4, 0x081C, 5),
        F("cc:4:4", Flow8Value.Eq, 0x085C, 0x0857, 6, 0x0858, 5, 0x085D, 0, 0x085E, 1),
        F("cc:5:4", Flow8Value.Eq, 0x089B, 0x0897, 5, 0x0898, 4, 0x089E, 2, 0x089F, 3),
        F("cc:6:4", Flow8Value.Eq, 0x08DA, 0x08D8, 3, 0x08D9, 2, 0x08DF, 4, 0x08E0, 5),
        F("cc:0:14", Flow8Value.Level, 0x0052, 0x0050, 3, 0x0051, 2, 0x0053, 0, 0x0054, 1),
        F("cc:1:14", Flow8Value.Level, 0x0098, 0x009B, 2, 0x009C, 3, 0x009D, 4, 0x009E, 5),
        F("cc:2:14", Flow8Value.Level, 0x00E5, 0x00E6, 0, 0x00E7, 1, 0x00E8, 2, 0x00E9, 3),
        F("cc:3:14", Flow8Value.Level, 0x0132, 0x0130, 3, 0x0131, 2, 0x0133, 0, 0x0134, 1),
        F("cc:4:14", Flow8Value.Level, 0x0178, 0x017B, 2, 0x017C, 3, 0x017D, 4, 0x017E, 5),
        F("cc:5:14", Flow8Value.Level, 0x01C5, 0x01C6, 0, 0x01C7, 1, 0x01C8, 2, 0x01C9, 3),
        F("cc:6:14", Flow8Value.Level, 0x0212, 0x0210, 3, 0x0211, 2, 0x0213, 0, 0x0214, 1),
        F("cc:0:15", Flow8Value.Level, 0x0052, 0x0053, 0, 0x0054, 1, 0x0057, 4, 0x0058, 5),
        F("cc:1:15", Flow8Value.Level, 0x0098, 0x0096, 3, 0x0097, 2, 0x009D, 4, 0x009E, 5),
        F("cc:2:15", Flow8Value.Level, 0x00EC, 0x00E8, 5, 0x00E9, 4, 0x00ED, 0, 0x00EE, 1),
        F("cc:3:15", Flow8Value.Level, 0x0132, 0x0133, 0, 0x0134, 1, 0x0137, 4, 0x0138, 5),
        F("cc:4:15", Flow8Value.Level, 0x0178, 0x0176, 3, 0x0177, 2, 0x017D, 4, 0x017E, 5),
        F("cc:5:15", Flow8Value.Level, 0x01CC, 0x01C8, 5, 0x01C9, 4, 0x01CD, 0, 0x01CE, 1),
        F("cc:6:15", Flow8Value.Level, 0x0212, 0x0213, 0, 0x0214, 1, 0x0217, 4, 0x0218, 5),
        F("cc:0:16", Flow8Value.Level, 0x0059, 0x005A, 0, 0x005B, 1, 0x005C, 2, 0x005D, 3),
        F("cc:1:16", Flow8Value.Level, 0x00A6, 0x00A4, 3, 0x00A5, 2, 0x00A7, 0, 0x00A8, 1),
        F("cc:2:16", Flow8Value.Level, 0x00EC, 0x00EF, 2, 0x00F0, 3, 0x00F1, 4, 0x00F2, 5),
        F("cc:3:16", Flow8Value.Level, 0x0139, 0x013A, 0, 0x013B, 1, 0x013C, 2, 0x013D, 3),
        F("cc:4:16", Flow8Value.Level, 0x0186, 0x0184, 3, 0x0185, 2, 0x0187, 0, 0x0188, 1),
        F("cc:5:16", Flow8Value.Level, 0x01CC, 0x01CF, 2, 0x01D0, 3, 0x01D1, 4, 0x01D2, 5),
        F("cc:6:16", Flow8Value.Level, 0x0219, 0x021A, 0, 0x021B, 1, 0x021C, 2, 0x021D, 3),
        F("cc:0:17", Flow8Value.Level, 0x0060, 0x005E, 3, 0x005F, 2, 0x0061, 0, 0x0062, 1),
        F("cc:1:17", Flow8Value.Level, 0x00A6, 0x00A9, 2, 0x00AA, 3, 0x00AB, 4, 0x00AC, 5),
        F("cc:2:17", Flow8Value.Level, 0x00F3, 0x00F4, 0, 0x00F5, 1, 0x00F6, 2, 0x00F7, 3),
        F("cc:3:17", Flow8Value.Level, 0x0140, 0x013E, 3, 0x013F, 2, 0x0141, 0, 0x0142, 1),
        F("cc:4:17", Flow8Value.Level, 0x0186, 0x0189, 2, 0x018A, 3, 0x018B, 4, 0x018C, 5),
        F("cc:5:17", Flow8Value.Level, 0x01D3, 0x01D4, 0, 0x01D5, 1, 0x01D6, 2, 0x01D7, 3),
        F("cc:6:17", Flow8Value.Level, 0x0220, 0x021E, 3, 0x021F, 2, 0x0221, 0, 0x0222, 1),
        F("cc:7:7", Flow8Value.Level, 0x04C7, 0x04C8, 0, 0x04C9, 1, 0x04CA, 2, 0x04CB, 3),
        F("cc:8:7", Flow8Value.Level, 0x0338, 0x033B, 2, 0x033C, 3, 0x033D, 4, 0x033E, 5),
        F("cc:9:7", Flow8Value.Level, 0x0338, 0x0336, 3, 0x0337, 2, 0x033D, 4, 0x033E, 5),
        F("cc:10:7", Flow8Value.Level, 0x03D2, 0x03D0, 3, 0x03D1, 2, 0x03D3, 0, 0x03D4, 1),
        F("cc:11:7", Flow8Value.Level, 0x0418, 0x041B, 2, 0x041C, 3, 0x041D, 4, 0x041E, 5),
        F("cc:7:10", Flow8Value.Pan, 0x054C, 0x0547, 6, 0x0548, 5, 0x0549, 4, 0x054E, 1),
        F("cc:7:8", Flow8Value.Limiter, 0x0B42, 0x0B45, 2, 0x0B46, 3, 0x0B47, 4, 0x0B48, 5),
        F("cc:8:8", Flow8Value.Limiter, 0x08FD, 0x08FE, 0, 0x08FF, 1, 0x0900, 2, 0x0901, 3),
        F("cc:7:11", Flow8Value.Eq, 0x0B49, 0x0B45, 5, 0x0B46, 4, 0x0B4C, 2, 0x0B4D, 3),
        F("cc:8:11", Flow8Value.Eq, 0x0904, 0x08FF, 6, 0x0900, 5, 0x0905, 0, 0x0906, 1),
        F("cc:7:12", Flow8Value.Eq, 0x0B50, 0x0B4B, 6, 0x0B4C, 5, 0x0B51, 0, 0x0B52, 1),
        F("cc:8:12", Flow8Value.Eq, 0x0904, 0x0902, 3, 0x0903, 2, 0x0909, 4, 0x090A, 5),
        F("cc:7:13", Flow8Value.Eq, 0x0B50, 0x0B4E, 3, 0x0B4F, 2, 0x0B55, 4, 0x0B56, 5),
        F("cc:8:13", Flow8Value.Eq, 0x090B, 0x0907, 5, 0x0908, 4, 0x090E, 2, 0x090F, 3),
        F("cc:7:14", Flow8Value.Eq, 0x0B57, 0x0B53, 5, 0x0B54, 4, 0x0B5A, 2, 0x0B5B, 3),
        F("cc:8:14", Flow8Value.Eq, 0x0912, 0x090D, 6, 0x090E, 5, 0x0913, 0, 0x0914, 1),
        F("cc:7:15", Flow8Value.Eq, 0x0B5E, 0x0B59, 6, 0x0B5A, 5, 0x0B5F, 0, 0x0B60, 1),
        F("cc:8:15", Flow8Value.Eq, 0x0912, 0x0910, 3, 0x0911, 2, 0x0917, 4, 0x0918, 5),
        F("cc:7:16", Flow8Value.Eq, 0x0B5E, 0x0B5C, 3, 0x0B5D, 2, 0x0B63, 4, 0x0B64, 5),
        F("cc:8:16", Flow8Value.Eq, 0x0919, 0x0915, 5, 0x0916, 4, 0x091C, 2, 0x091D, 3),
        F("cc:7:17", Flow8Value.Eq, 0x0B65, 0x0B61, 5, 0x0B62, 4, 0x0B68, 2, 0x0B69, 3),
        F("cc:8:17", Flow8Value.Eq, 0x0920, 0x091B, 6, 0x091C, 5, 0x0921, 0, 0x0922, 1),
        F("cc:7:18", Flow8Value.Eq, 0x0B6C, 0x0B67, 6, 0x0B68, 5, 0x0B6D, 0, 0x0B6E, 1),
        F("cc:8:18", Flow8Value.Eq, 0x0920, 0x091E, 3, 0x091F, 2, 0x0925, 4, 0x0926, 5),
        F("cc:7:19", Flow8Value.Eq, 0x0B6C, 0x0B6A, 3, 0x0B6B, 2, 0x0B71, 4, 0x0B72, 5),
        F("cc:8:19", Flow8Value.Eq, 0x0927, 0x0923, 5, 0x0924, 4, 0x092A, 2, 0x092B, 3),
    };

    /// <summary>Single-byte switches: mute (cc 5), solo (cc 6), 48 V (cc 12). Non-zero = on.</summary>
    private static readonly (string Key, int Offset)[] Switches =
    {
        ("cc:0:5", 0x04CC), ("cc:1:5", 0x04CD), ("cc:2:5", 0x04CF), ("cc:3:5", 0x04D0),
        ("cc:4:5", 0x04D1), ("cc:5:5", 0x04D2), ("cc:6:5", 0x04D3),
        ("cc:0:6", 0x04DF), ("cc:1:6", 0x04E0), ("cc:2:6", 0x04E1), ("cc:3:6", 0x04E2),
        ("cc:4:6", 0x04E4), ("cc:5:6", 0x04E5), ("cc:6:6", 0x04E6),
        ("cc:0:12", 0x0737), ("cc:1:12", 0x0778),
    };

    /// <summary>Low cut (cc 9) in Hz as two 7-bit bytes, low then high.</summary>
    private static readonly (string Key, int Low)[] LowCuts =
    {
        ("cc:0:9", 0x0742), ("cc:1:9", 0x0784), ("cc:2:9", 0x07C5),
        ("cc:3:9", 0x0806), ("cc:4:9", 0x0848), ("cc:5:9", 0x0889),
    };

    /// <summary>Effects: preset 1–16, parameter 1 (0–100), parameter 2 (A/B) for FX 1 and FX 2.</summary>
    private static readonly (int Channel, int Param1, int Param2, int Preset)[] Effects =
    {
        (Flow8.Fx1SlotChannel, 0x0BC5, 0x0BC6, 0x0BC9),
        (Flow8.Fx1SlotChannel + 1, 0x0BCD, 0x0BCF, 0x0BD1),
    };

    /// <summary>True for a FLOW 8 settings copy (Behringer, model 0x21, long enough).</summary>
    public static bool IsDump(byte[]? data) =>
        data is { Length: >= MinimumLength } &&
        data[0] == 0xF0 && data[1] == 0x00 && data[2] == 0x20 && data[3] == 0x32 && data[4] == 0x21;

    /// <summary>
    /// Every value found in the copy, keyed like the panel's settings ("cc:channel:number", "pc:channel"),
    /// already converted to what the panel would send for it.
    /// </summary>
    public static Dictionary<string, int> Read(byte[] data)
    {
        var values = new Dictionary<string, int>();
        if (!IsDump(data)) return values;

        foreach (var f in Floats)
        {
            if (ReadFloat(data, f) is { } v) values[f.Key] = ToControl(f.Kind, v);
        }
        foreach (var (key, offset) in Switches)
        {
            if (offset < data.Length) values[key] = data[offset] != 0 ? 127 : 0;
        }
        foreach (var (key, low) in LowCuts)
        {
            if (low + 1 >= data.Length) continue;
            int hz = data[low] + data[low + 1] * 128;
            values[key] = (int)Math.Round(Math.Clamp((hz - 20) / 580.0, 0, 1) * 127);
        }
        foreach (var (channel, p1, p2, preset) in Effects)
        {
            if (preset >= data.Length) continue;
            if (data[preset] is >= 1 and <= 16) values[$"pc:{channel}"] = data[preset];
            values[$"cc:{channel}:1"] = Math.Min((int)data[p1], 100);
            values[$"cc:{channel}:2"] = data[p2] != 0 ? 127 : 0;
        }
        return values;
    }

    private static float? ReadFloat(byte[] data, FloatAt f)
    {
        int max = Math.Max(Math.Max(f.Msb, f.D0), Math.Max(Math.Max(f.D1, f.D2), f.D3));
        if (max >= data.Length) return null;
        byte msb = data[f.Msb];
        Span<byte> bytes = stackalloc byte[4];
        bytes[0] = Restore(data[f.D0], msb, f.B0);
        bytes[1] = Restore(data[f.D1], msb, f.B1);
        bytes[2] = Restore(data[f.D2], msb, f.B2);
        bytes[3] = Restore(data[f.D3], msb, f.B3);
        float value = BitConverter.ToSingle(bytes); // little-endian on every Windows PC
        return float.IsFinite(value) ? value : null;
    }

    /// <summary>Puts a float into a settings copy the way the mixer does (for tests).</summary>
    internal static void Write(byte[] data, string key, float value)
    {
        var f = Floats.First(x => x.Key == key);
        var bytes = BitConverter.GetBytes(value);
        Put(data, f.Msb, f.D0, f.B0, bytes[0]);
        Put(data, f.Msb, f.D1, f.B1, bytes[1]);
        Put(data, f.Msb, f.D2, f.B2, bytes[2]);
        Put(data, f.Msb, f.D3, f.B3, bytes[3]);
    }

    private static void Put(byte[] data, int msb, int at, int bit, byte b)
    {
        data[at] = (byte)(b & 0x7F);
        data[msb] = (byte)((data[msb] & ~(1 << bit)) | (((b >> 7) & 1) << bit));
    }

    /// <summary>All settings keys a settings copy can contain (for tests).</summary>
    internal static IEnumerable<string> FloatKeys => Floats.Select(f => f.Key);

    private static byte Restore(byte b, byte msb, int bit) => (byte)((b & 0x7F) | (((msb >> bit) & 1) << 7));

    /// <summary>Converts a mixer value into the panel's control value (the same scale the USB MIDI commands use).</summary>
    public static int ToControl(Flow8Value kind, double v) => kind switch
    {
        Flow8Value.Level => v < -70 ? 0 : 1 + (int)Math.Round((Math.Min(v, 10) + 70) / 80 * 126),
        Flow8Value.Gain => Scale(v, -20, 60),
        Flow8Value.Limiter => Scale(v, -30, 0),
        Flow8Value.Compressor => (int)Math.Round(Math.Clamp(v, 0, 1) * 100),
        Flow8Value.Pan => Centered(Math.Clamp(v, -1, 1)),
        Flow8Value.Eq => Centered(Math.Clamp(v, -15, 15) / 15),
        _ => 0,
    };

    private static int Scale(double v, double min, double max) =>
        (int)Math.Round(Math.Clamp((v - min) / (max - min), 0, 1) * 127);

    /// <summary>−1 … +1 with 0 exactly at 64, as on the mixer's MIDI scale.</summary>
    private static int Centered(double t) => 64 + (int)Math.Round(t < 0 ? t * 64 : t * 63);

    /// <summary>
    /// Whether a value read back from the mixer agrees with what the panel sent (allowing for rounding).
    /// A control that repeatedly disagrees is read from the wrong place and is left out of syncing.
    /// </summary>
    public static bool Matches(int sent, int readBack) => Math.Abs(sent - readBack) <= 2;
}
