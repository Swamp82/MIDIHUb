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
    /// Style key → colour and icon. The key is normally the device name, so a keyboard's input and output
    /// ports share one style. For devices Windows lists under a duplicated name ("USB MIDI Interface",
    /// "USB MIDI Interface (2)") the input and output with the same name may be different cables, so there
    /// the key is the board key ("in:…" / "out:…") — see <see cref="DeviceStyles.KeyFor"/>.
    /// Devices without an entry get a colour and an icon guessed from their name.
    /// </summary>
    public Dictionary<string, DeviceStyle> Styles { get; set; } = new();

    public bool MinimizeToTray { get; set; } = true;

    public bool StartMinimized { get; set; }

    public bool HideClockInMonitor { get; set; } = true;

    /// <summary>
    /// FLOW 8 panel: the values last sent to the mixer (the mixer cannot report them), keyed by
    /// "cc:channel:number" or "pc:channel". Lets the panel reopen as you left it.
    /// </summary>
    public Dictionary<string, int> Flow8 { get; set; } = new();

    /// <summary>The MIDI output the FLOW 8 panel last used.</summary>
    public string? Flow8Output { get; set; }

    /// <summary>
    /// FLOW 8 Bluetooth sync: ask the mixer for its settings every this many seconds (0 = off),
    /// so the panel follows knobs turned on the mixer itself.
    /// </summary>
    public int Flow8SyncSeconds { get; set; }

    /// <summary>
    /// FLOW 8 controls whose value read back from the mixer didn't match what was sent, so their position
    /// in the settings copy is wrong: they are no longer updated from the mixer.
    /// </summary>
    public HashSet<string> Flow8SyncSkip { get; set; } = new();

    /// <summary>BOSS RC-5 module settings.</summary>
    public Rc5Settings Rc5 { get; set; } = new();

    /// <summary>Live scenes: saved setups to switch between with one click, a footswitch or a program change.</summary>
    public SceneSettings Scenes { get; set; } = new();

    /// <summary>MIDI clock module: tempo, where the clock comes from and which devices get it.</summary>
    public ClockSettings Clock { get; set; } = new();

    /// <summary>CC mapping module: controllers turned into other controllers.</summary>
    public List<CcMap> CcMaps { get; set; } = new();

    /// <summary>Which modules are switched on, by <see cref="ModuleInfo.Id"/>. Missing = the module's default.</summary>
    public Dictionary<string, bool> Modules { get; set; } = new();

    /// <summary>The module page shown last.</summary>
    public string? ActiveModule { get; set; }

    /// <summary>
    /// Modules shown in their own window (e.g. on a second screen), with where that window was.
    /// A module not listed here is shown inside the main window.
    /// </summary>
    public Dictionary<string, WindowPlacement> ModuleWindows { get; set; } = new();

    /// <summary>Where the main window was, so it reopens on the same screen.</summary>
    public WindowPlacement? MainWindow { get; set; }

    public bool IsModuleOn(string id) =>
        Modules.TryGetValue(id, out var on) ? on : HubModules.Find(id)?.OnByDefault ?? false;

    public void SetModule(string id, bool on) => Modules[id] = on;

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
        config.Flow8 ??= new();
        config.Modules ??= new();
        config.Flow8SyncSkip ??= new();
        config.Rc5 ??= new();
        config.Rc5.Normalize();
        config.Scenes ??= new();
        config.Scenes.Normalize();
        config.Clock ??= new();
        config.Clock.Normalize();
        config.CcMaps ??= new();
        config.CcMaps.RemoveAll(m => m == null);
        foreach (var m in config.CcMaps) m.Normalize();
        config.Flow8SyncSeconds = Math.Clamp(config.Flow8SyncSeconds, 0, 600);
        config.ModuleWindows ??= new();
        foreach (var key in config.ModuleWindows.Where(kv => kv.Value == null).Select(kv => kv.Key).ToList())
            config.ModuleWindows.Remove(key);
        // Anyone who already used the FLOW 8 panel keeps it after the update.
        if (!config.Modules.ContainsKey(HubModules.Flow8) && (config.Flow8.Count > 0 || config.Flow8Output != null))
            config.Modules[HubModules.Flow8] = true;
        foreach (var style in config.Styles.Values.Where(s => s != null))
        {
            // Ignore hand-edited colours that are not "#RRGGBB" rather than failing later while drawing.
            if (style.Color != null && !DeviceStyles.IsHexColor(style.Color)) style.Color = null;
            if (!Enum.IsDefined(style.Icon)) style.Icon = DeviceKind.Auto;
        }
        foreach (var key in config.Styles.Where(kv => kv.Value == null).Select(kv => kv.Key).ToList())
            config.Styles.Remove(key);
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

    /// <summary>
    /// The style key for a port: the plain device name, or the board key itself when the name is
    /// ambiguous (see <see cref="DeviceNaming.IsAmbiguous"/>), so ports that may be different cables
    /// never share a colour.
    /// </summary>
    public static string KeyFor(string boardKey, IEnumerable<string> allDeviceNames)
    {
        var device = BoardKeys.Device(boardKey);
        return DeviceNaming.IsAmbiguous(device, allDeviceNames) ? boardKey : device;
    }

    /// <summary>The Windows name behind a style key (strips "in:"/"out:").</summary>
    public static string DeviceOf(string styleKey) => BoardKeys.IsKey(styleKey) ? BoardKeys.Device(styleKey) : styleKey;

    public static DeviceStyle Of(HubConfig config, string styleKey) =>
        config.Styles.TryGetValue(styleKey, out var s) ? s : new DeviceStyle();

    /// <summary>The chosen colour, or a stable automatic one picked from the style key.</summary>
    public static string ColorOf(HubConfig config, string styleKey)
    {
        var c = Of(config, styleKey).Color;
        if (!string.IsNullOrEmpty(c) && IsHexColor(c)) return c;
        int hash = 17;
        foreach (char ch in styleKey) hash = unchecked(hash * 31 + ch);
        return Palette[(int)((uint)hash % Palette.Length)];
    }

    /// <summary>The chosen icon, or one guessed from the Windows name.</summary>
    public static DeviceKind KindOf(HubConfig config, string styleKey)
    {
        var k = Of(config, styleKey).Icon;
        return k != DeviceKind.Auto ? k : Guess(DeviceOf(styleKey));
    }

    public static void Set(HubConfig config, string device, string? color, DeviceKind icon)
    {
        var style = new DeviceStyle { Color = string.IsNullOrEmpty(color) ? null : color, Icon = icon };
        if (style.IsDefault) config.Styles.Remove(device);
        else config.Styles[device] = style;
    }

    public static bool IsHexColor(string? s) =>
        s != null && s.Length == 7 && s[0] == '#' && s.Skip(1).All(Uri.IsHexDigit);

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
    private static readonly System.Text.RegularExpressions.Regex NumberSuffix = new(@"^(.*) \((\d+)\)$");

    /// <summary>
    /// True when Windows lists more than one device under this name ("X", "X (2)", …), so the input
    /// "X (2)" and the output "X (2)" are not guaranteed to be the same physical device.
    /// </summary>
    public static bool IsAmbiguous(string name, IEnumerable<string> allNames)
    {
        var m = NumberSuffix.Match(name);
        if (m.Success && int.Parse(m.Groups[2].Value) >= 2) return true;
        var prefix = name + " (";
        return allNames.Any(n => n.StartsWith(prefix, StringComparison.Ordinal) && NumberSuffix.IsMatch(n));
    }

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

/// <summary>A window's position and size in screen pixels.</summary>
public sealed class WindowPlacement
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Maximized { get; set; }
}

public sealed class ClockSettings
{
    public double Bpm { get; set; } = 120;

    /// <summary>Input whose clock is followed and passed on, or null for Music Hub's own clock.</summary>
    public string? Source { get; set; }

    /// <summary>Outputs that get the clock and start/stop.</summary>
    public List<string> Outputs { get; set; } = new();

    /// <summary>Learned controls ("input|status|data1") for tap tempo, start and stop.</summary>
    public string? TapTrigger { get; set; }
    public string? StartTrigger { get; set; }
    public string? StopTrigger { get; set; }

    public void Normalize()
    {
        Bpm = Math.Clamp(Bpm, Core.Rc5.MinBpm, Core.Rc5.MaxBpm);
        Outputs ??= new();
        Outputs = Outputs.Where(o => !string.IsNullOrEmpty(o)).Distinct().ToList();
        if (string.IsNullOrEmpty(Source)) Source = null;
    }
}

public sealed class Rc5Settings
{
    public string? Output { get; set; }
    public string? Input { get; set; }

    /// <summary>The RC-5's RX CTL CH (1–16).</summary>
    public int Channel { get; set; } = 1;

    /// <summary>Program number sent for memory 1: 0 (usual for Roland) or 1.</summary>
    public int FirstProgram { get; set; }

    /// <summary>Send CC value 0 when a pad is released (as many footswitch controllers do).</summary>
    public bool SendRelease { get; set; } = true;

    public int Memory { get; set; } = 1;
    public double Bpm { get; set; } = 120;

    /// <summary>Send MIDI clock to the RC-5 (it follows when its SYNC CLOCK is AUTO).</summary>
    public bool SendClock { get; set; }

    public List<Rc5Pad> Pads { get; set; } = Core.Rc5.DefaultPads();

    public void Normalize()
    {
        Channel = Math.Clamp(Channel, 1, 16);
        FirstProgram = FirstProgram == 1 ? 1 : 0;
        Memory = Math.Clamp(Memory, 1, Core.Rc5.Memories);
        Bpm = Math.Clamp(Bpm, Core.Rc5.MinBpm, Core.Rc5.MaxBpm);
        Pads ??= Core.Rc5.DefaultPads();
        Pads.RemoveAll(p => p == null);
        foreach (var p in Pads)
        {
            p.Cc = Math.Clamp(p.Cc, Core.Rc5.FirstCc, Core.Rc5.LastCc);
            p.Function ??= "";
        }
        if (Pads.Count == 0) Pads = Core.Rc5.DefaultPads();
    }
}
