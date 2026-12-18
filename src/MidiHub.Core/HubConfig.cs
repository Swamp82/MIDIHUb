using System.Text.Json;
using System.Text.Json.Serialization;

namespace MidiHub.Core;

/// <summary>Everything the app saves: routes, device nicknames and options.</summary>
public sealed class HubConfig
{
    public int Version { get; set; } = 1;

    public List<Route> Routes { get; set; } = new();

    /// <summary>Device name → nickname shown in the UI (e.g. "USB MIDI Interface (2)" → "Stage piano").</summary>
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
        config.Board ??= new();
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

    public string DisplayName(string device) =>
        Aliases.TryGetValue(device, out var alias) && !string.IsNullOrWhiteSpace(alias)
            ? $"{alias}  [{device}]"
            : device;

    public string ShortName(string device) =>
        Aliases.TryGetValue(device, out var alias) && !string.IsNullOrWhiteSpace(alias) ? alias : device;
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
