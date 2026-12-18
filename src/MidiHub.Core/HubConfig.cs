using System.Text.Json;
using System.Text.Json.Serialization;

namespace MidiHub.Core;

/// <summary>Everything the app saves: routes, device nicknames and options.</summary>
public sealed class HubConfig
{
    public int Version { get; set; } = 2;

    public List<Route> Routes { get; set; } = new();

    /// <summary>
    /// Board key ("in:Device" / "out:Device") → nickname shown in the UI.
    /// Inputs and outputs are named separately: Windows may number the input and output ports of
    /// identically named devices in different orders, so "X (2)" in and "X (2)" out can be different keyboards.
    /// </summary>
    public Dictionary<string, string> Aliases { get; set; } = new();

    /// <summary>
    /// Open every input even if no route uses it, so its activity light and the monitor work.
    /// When off, unused devices stay free for other programs.
    /// </summary>
    public bool OpenAllInputs { get; set; } = true;

    /// <summary>
    /// Blocks on the patch board: "in:Device name" / "out:Device name" → position (in 96-dpi units).
    /// A device is "on the board" when it has an entry here.
    /// </summary>
    public Dictionary<string, BoardPosition> Board { get; set; } = new();

    /// <summary>
    /// Device name (without "in:"/"out:") → colour and icon. One style per physical device, so a keyboard's
    /// input and output ports look the same. Devices without an entry get a colour and an icon guessed from their name.
    /// </summary>
    public Dictionary<string, DeviceStyle> Styles { get; set; } = new();

    public bool MinimizeToTray { get; set; } = true;

    public bool StartMinimized { get; set; }

    public bool HideClockInMonitor { get; set; } = true;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static HubConfig FromJson(string json)
    {
        var config = JsonSerializer.Deserialize<HubConfig>(json, JsonOptions) ?? new HubConfig();
        config.Routes ??= new();
        config.Aliases ??= new();
        if (config.Version < 2)
        {
            // Version 1 nicknames applied to an input and an output at once, which could put one
            // device's name on another device's port. Drop them rather than keep wrong labels.
            foreach (var key in config.Aliases.Keys.Where(k => !BoardKeys.IsKey(k)).ToList())
                config.Aliases.Remove(key);
            config.Version = 2;
        }
        config.Board ??= new();
        config.Styles ??= new();
        foreach (var r in config.Routes) r.Normalize();
        return config;
    }

    public static HubConfig Load(string path)
    {
        if (!File.Exists(path)) return new HubConfig();
        return FromJson(File.ReadAllText(path));
    }

    /// <summary>Writes atomically (temp file + replace) so a crash cannot leave a half-written file.</summary>
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, ToJson());
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Nickname for a board key, or null if it has none.</summary>
    public string? AliasOf(string key) =>
        Aliases.TryGetValue(key, out var alias) && !string.IsNullOrWhiteSpace(alias) ? alias : null;

    /// <summary>Nickname if set, otherwise the Windows port name.</summary>
    public string NameOf(string key) => AliasOf(key) ?? BoardKeys.Device(key);

    public string InputName(string device) => NameOf(BoardKeys.Input(device));
    public string OutputName(string device) => NameOf(BoardKeys.Output(device));

    /// <summary>"Nickname  [Windows name]", or just the Windows name.</summary>
    public string DisplayNameOf(string key) =>
        AliasOf(key) is { } alias ? $"{alias}  [{BoardKeys.Device(key)}]" : BoardKeys.Device(key);
}

/// <summary>What a device is, which picks the icon drawn for it.</summary>
public enum DeviceKind
{
    Auto,
    Keyboard,
    Pads,
    Synth,
    Drums,
    Controller,
    Wireless,
    Interface,
    Computer,
    Generic,
}

public sealed class DeviceStyle
{
    /// <summary>"#RRGGBB", or null for the automatic colour.</summary>
    public string? Color { get; set; }

    public DeviceKind Icon { get; set; } = DeviceKind.Auto;

    public bool IsDefault => string.IsNullOrEmpty(Color) && Icon == DeviceKind.Auto;
}

public static class DeviceStyles
{
    /// <summary>The colours offered in the picker; automatic colours are taken from this list too.</summary>
    public static readonly string[] Palette =
    {
        "#4F8CFF", "#22B8A6", "#F28C38", "#E5484D", "#A970FF",
        "#F5C542", "#4CC36A", "#EC6CB9", "#7A8699", "#3FB8E8",
    };

    public static DeviceStyle Of(HubConfig config, string device) =>
        config.Styles.TryGetValue(device, out var s) ? s : new DeviceStyle();

    /// <summary>The device's chosen colour, or a stable automatic one picked from its name.</summary>
    public static string ColorOf(HubConfig config, string device)
    {
        var c = Of(config, device).Color;
        if (!string.IsNullOrEmpty(c) && IsHexColor(c)) return c;
        int hash = 17;
        foreach (char ch in device) hash = unchecked(hash * 31 + ch);
        return Palette[(int)((uint)hash % Palette.Length)];
    }

    /// <summary>The device's chosen icon, or one guessed from its Windows name.</summary>
    public static DeviceKind KindOf(HubConfig config, string device)
    {
        var k = Of(config, device).Icon;
        return k != DeviceKind.Auto ? k : Guess(device);
    }

    public static void Set(HubConfig config, string device, string? color, DeviceKind icon)
    {
        var style = new DeviceStyle { Color = string.IsNullOrEmpty(color) ? null : color, Icon = icon };
        if (style.IsDefault) config.Styles.Remove(device);
        else config.Styles[device] = style;
    }

    public static bool IsHexColor(string s) =>
        s.Length == 7 && s[0] == '#' && s.Skip(1).All(Uri.IsHexDigit);

    public static DeviceKind Guess(string name)
    {
        var n = name.ToLowerInvariant();
        bool Has(params string[] words) => words.Any(n.Contains);
        if (Has("loopmidi", "virtual", "wavetable", "microsoft", "loopbe", "rtpmidi", "network")) return DeviceKind.Computer;
        if (Has("wireless", "bluetooth", "widi", "wi-fi", "wifi")) return DeviceKind.Wireless;
        if (Has("drum", "td-", "dtx", "alesis nitro")) return DeviceKind.Drums;
        if (Has("pad", "mpd", "launchpad", "maschine", "beatstep")) return DeviceKind.Pads;
        if (Has("piano", "keys", "keyboard", "casio", "yamaha", "kawai", "nord", "keystation", "keylab", "oxygen", "smk", "key"))
            return DeviceKind.Keyboard;
        if (Has("synth", "fm-", "fm1", "fm-1", "moog", "minilogue", "microkorg", "juno", "volca", "module"))
            return DeviceKind.Synth;
        if (Has("fader", "control", "nanokontrol", "x-touch", "midimix")) return DeviceKind.Controller;
        if (Has("usb-midi", "usb midi", "midisport", "um-one", "uno", "interface", "midiport", "cable")) return DeviceKind.Interface;
        return DeviceKind.Generic;
    }
}

public sealed class BoardPosition
{
    public float X { get; set; }
    public float Y { get; set; }
}

public static class BoardKeys
{
    public static string Input(string device) => "in:" + device;
    public static string Output(string device) => "out:" + device;
    public static bool IsInput(string key) => key.StartsWith("in:", StringComparison.Ordinal);
    public static bool IsKey(string key) => IsInput(key) || key.StartsWith("out:", StringComparison.Ordinal);
    public static string Device(string key) => key[(key.IndexOf(':') + 1)..];
}

public static class RouteExtensions
{
    /// <summary>Clamps every setting to its valid range (protects against hand-edited presets).</summary>
    public static void Normalize(this Route r)
    {
        if (r.Id == Guid.Empty) r.Id = Guid.NewGuid();
        r.Name ??= "";
        r.Input ??= "";
        r.Output ??= "";
        r.InputChannel = Math.Clamp(r.InputChannel, 0, 16);
        r.OutputChannel = Math.Clamp(r.OutputChannel, 0, 16);
        r.LowNote = Math.Clamp(r.LowNote, 0, 127);
        r.HighNote = Math.Clamp(r.HighNote, 0, 127);
        if (r.LowNote > r.HighNote) (r.LowNote, r.HighNote) = (r.HighNote, r.LowNote);
        r.Transpose = Math.Clamp(r.Transpose, -48, 48);
        r.VelocityScale = Math.Clamp(r.VelocityScale, 1, 200);
        r.FixedVelocity = Math.Clamp(r.FixedVelocity, 0, 127);
        r.Pass &= MessageFilter.All;
    }
}

public static class DeviceNaming
{
    /// <summary>
    /// Windows can list several identical devices with the same name (three of the same USB-MIDI cable, say).
    /// This gives the second one " (2)", the third " (3)", and so on, so routes can tell them apart.
    /// </summary>
    public static List<string> MakeUnique(IEnumerable<string> names)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var result = new List<string>();
        foreach (var raw in names)
        {
            var name = string.IsNullOrWhiteSpace(raw) ? "Unnamed device" : raw.Trim();
            counts[name] = counts.TryGetValue(name, out var n) ? n + 1 : 1;
            result.Add(counts[name] == 1 ? name : $"{name} ({counts[name]})");
        }
        return result;
    }
}
