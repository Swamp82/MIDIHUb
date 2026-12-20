using System.Text.Json;

namespace MidiHub.Core;

/// <summary>
/// A saved live setup: which wires are connected (with their splits, transpose and filters), plus,
/// optionally, a FLOW 8 snapshot and an RC-5 memory to call up with it.
/// </summary>
public sealed class Scene
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public List<Route> Routes { get; set; } = new();

    /// <summary>FLOW 8 snapshot 1–15 to load with this scene, or null to leave the mixer alone.</summary>
    public int? Flow8Snapshot { get; set; }

    /// <summary>RC-5 memory 1–99 to select with this scene, or null to leave the looper alone.</summary>
    public int? Rc5Memory { get; set; }

    /// <summary>Tempo to set on the MIDI clock with this scene, or null to keep the current tempo.</summary>
    public double? Bpm { get; set; }

    /// <summary>A learned key, pad, footswitch or program change ("input|status|data1") that calls up this scene.</summary>
    public string? Trigger { get; set; }
}

/// <summary>Scenes in the order they're shown, and which one is live.</summary>
public sealed class SceneSettings
{
    public List<Scene> List { get; set; } = new();
    public Guid? Current { get; set; }

    /// <summary>Learned triggers for "next scene" and "previous scene".</summary>
    public string? NextTrigger { get; set; }
    public string? PreviousTrigger { get; set; }

    public void Normalize()
    {
        List ??= new();
        List.RemoveAll(s => s == null);
        foreach (var s in List)
        {
            s.Name ??= "";
            s.Routes ??= new();
            s.Routes.RemoveAll(r => r == null);
            foreach (var r in s.Routes) r.Normalize();
            if (s.Flow8Snapshot is < 1 or > 15) s.Flow8Snapshot = null;
            if (s.Rc5Memory is < 1 or > Rc5.Memories) s.Rc5Memory = null;
            if (s.Bpm is { } bpm) s.Bpm = Math.Clamp(bpm, Rc5.MinBpm, Rc5.MaxBpm);
        }
        // Two scenes can't share an id (hand-edited or copied files).
        var seen = new HashSet<Guid>();
        foreach (var s in List.Where(s => !seen.Add(s.Id))) s.Id = Guid.NewGuid();
        if (Current is { } id && List.All(s => s.Id != id)) Current = null;
    }
}

public static class Scenes
{
    /// <summary>Copies a route, keeping its id (so an unchanged wire keeps playing across a scene change).</summary>
    public static Route Copy(Route route)
    {
        var copy = route.Clone();
        copy.Id = route.Id;
        return copy;
    }

    /// <summary>A new scene holding a copy of the current wires.</summary>
    public static Scene Capture(string name, IEnumerable<Route> routes) =>
        new() { Name = name, Routes = routes.Select(Copy).ToList() };

    /// <summary>Replaces a scene's wires with the current ones (its FLOW 8 / RC-5 / trigger stay).</summary>
    public static void Update(Scene scene, IEnumerable<Route> routes) => scene.Routes = routes.Select(Copy).ToList();

    /// <summary>
    /// The routes to use when <paramref name="scene"/> is called up. A wire that is the same in the scene and
    /// now keeps the current route object, so the router keeps it running: notes held through it carry on.
    /// Every other wire is replaced, and the router releases its held notes, so nothing hangs.
    /// </summary>
    public static List<Route> RoutesFor(Scene scene, IReadOnlyList<Route> current)
    {
        var now = current.ToDictionary(r => r.Id);
        return scene.Routes.Select(r => now.TryGetValue(r.Id, out var live) && Same(live, r) ? live : Copy(r)).ToList();
    }

    /// <summary>Whether the current wires are what the scene holds (same wires, same settings, any order).</summary>
    public static bool Matches(Scene scene, IReadOnlyList<Route> current)
    {
        if (scene.Routes.Count != current.Count) return false;
        var now = current.ToDictionary(r => r.Id);
        return scene.Routes.All(r => now.TryGetValue(r.Id, out var live) && Same(live, r));
    }

    public static bool Same(Route a, Route b) => JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b);

    /// <summary>The scene after (+1) or before (−1) the current one, wrapping round; the first if none is current.</summary>
    public static Scene? Step(SceneSettings settings, int direction)
    {
        var list = settings.List;
        if (list.Count == 0) return null;
        int index = list.FindIndex(s => s.Id == settings.Current);
        if (index < 0) return direction >= 0 ? list[0] : list[^1];
        return list[((index + direction) % list.Count + list.Count) % list.Count];
    }

    /// <summary>A name not yet used: "Scene 1", "Scene 2"…</summary>
    public static string NextName(SceneSettings settings)
    {
        for (int n = settings.List.Count + 1; ; n++)
        {
            string name = $"Scene {n}";
            if (settings.List.All(s => !string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))) return name;
        }
    }
}
