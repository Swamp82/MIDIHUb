namespace MidiHub.Core;

/// <summary>Something MIDI can be sent to (an output port, or a test double).</summary>
public interface IMidiOutputSink
{
    string Name { get; }
    void SendShort(int message);
    void SendSysEx(byte[] data);
}

/// <summary>
/// The routing core. MIDI input callbacks call <see cref="RouteShort"/> / <see cref="RouteSysEx"/>
/// from driver threads; the UI calls <see cref="Update"/> when routes or devices change.
///
/// The routing table is an immutable snapshot swapped atomically, so the hot path takes no locks
/// apart from the per-route held-note bookkeeping.
/// </summary>
public sealed class MidiRouter
{
    private sealed record Entry(RouteProcessor Processor, IMidiOutputSink Sink);

    private sealed record Binding(RouteProcessor Processor, string Input, IMidiOutputSink Sink);

    private static readonly Entry[] NoEntries = Array.Empty<Entry>();

    private volatile Dictionary<string, Entry[]> _table = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, Binding> _bindings = new();
    private readonly object _updateLock = new();

    /// <summary>
    /// Rebuilds the routing table. Routes that are disabled, removed, or now point somewhere else
    /// first release the notes they are holding, so nothing is left hanging.
    /// </summary>
    /// <param name="routes">All routes; disabled ones are skipped.</param>
    /// <param name="resolveOutput">Returns the open output for a device name, or null if it is not available.</param>
    /// <param name="inputAvailable">Returns true if the input device is open.</param>
    public void Update(IEnumerable<Route> routes, Func<string, IMidiOutputSink?> resolveOutput,
        Func<string, bool>? inputAvailable = null)
    {
        lock (_updateLock)
        {
            var newBindings = new Dictionary<Guid, Binding>();
            var table = new Dictionary<string, List<Entry>>(StringComparer.Ordinal);

            foreach (var route in routes)
            {
                if (!route.Enabled) continue;
                if (inputAvailable != null && !inputAvailable(route.Input)) continue;
                var sink = resolveOutput(route.Output);
                if (sink == null) continue;

                RouteProcessor processor;
                if (_bindings.TryGetValue(route.Id, out var old) &&
                    ReferenceEquals(old.Processor.Route, route) &&
                    old.Input == route.Input && ReferenceEquals(old.Sink, sink))
                {
                    processor = old.Processor; // keep held-note state
                }
                else
                {
                    processor = new RouteProcessor(route);
                }

                newBindings[route.Id] = new Binding(processor, route.Input, sink);
                if (!table.TryGetValue(route.Input, out var list))
                    table[route.Input] = list = new List<Entry>();
                list.Add(new Entry(processor, sink));
            }

            // Swap first so callbacks stop feeding the old processors, then release their notes.
            _table = table.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.Ordinal);

            foreach (var (id, old) in _bindings)
            {
                if (newBindings.TryGetValue(id, out var now) && ReferenceEquals(now.Processor, old.Processor))
                    continue;
                ReleaseInto(old.Processor, old.Sink);
            }

            _bindings.Clear();
            foreach (var kv in newBindings) _bindings[kv.Key] = kv.Value;
        }
    }

    /// <summary>Removes every route without sending anything (used when outputs have already gone away).</summary>
    public void Clear()
    {
        lock (_updateLock)
        {
            _table = new Dictionary<string, Entry[]>(StringComparer.Ordinal);
            _bindings.Clear();
        }
    }

    /// <summary>Sends note-offs for every note held through any route.</summary>
    public void ReleaseAllNotes()
    {
        lock (_updateLock)
        {
            foreach (var b in _bindings.Values) ReleaseInto(b.Processor, b.Sink);
        }
    }

    /// <summary>Routes a short message that arrived on <paramref name="input"/>. Returns how many messages were sent.</summary>
    public int RouteShort(string input, int message)
    {
        var entries = _table.TryGetValue(input, out var e) ? e : NoEntries;
        if (entries.Length == 0) return 0;

        Span<int> buffer = stackalloc int[RouteProcessor.MaxOutput];
        int sent = 0;
        foreach (var entry in entries)
        {
            int n = entry.Processor.Process(message, buffer);
            for (int i = 0; i < n; i++)
            {
                try { entry.Sink.SendShort(buffer[i]); sent++; }
                catch { /* a device vanished mid-send; the device watcher will clean up */ }
            }
        }
        return sent;
    }

    /// <summary>Routes a complete SysEx message (F0 ... F7).</summary>
    public int RouteSysEx(string input, byte[] data)
    {
        var entries = _table.TryGetValue(input, out var e) ? e : NoEntries;
        int sent = 0;
        foreach (var entry in entries)
        {
            if (!entry.Processor.PassesSysEx) continue;
            try { entry.Sink.SendSysEx(data); sent++; }
            catch { }
        }
        return sent;
    }

    /// <summary>Number of active routes that start at this input device.</summary>
    public int RouteCountFor(string input) => _table.TryGetValue(input, out var e) ? e.Length : 0;

    /// <summary>Number of active (enabled and connected) routes.</summary>
    public int ActiveRouteCount
    {
        get { lock (_updateLock) return _bindings.Count; }
    }

    /// <summary>True when the route is enabled and both of its devices are connected.</summary>
    public bool IsActive(Guid routeId)
    {
        lock (_updateLock) return _bindings.ContainsKey(routeId);
    }

    private static void ReleaseInto(RouteProcessor processor, IMidiOutputSink sink)
    {
        foreach (var msg in processor.ReleaseAll())
        {
            try { sink.SendShort(msg); } catch { }
        }
    }
}
