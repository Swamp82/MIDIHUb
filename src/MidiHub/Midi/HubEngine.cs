using System.Collections.Concurrent;
using MidiHub.Core;

namespace MidiHub.Midi;

public enum DeviceState
{
    /// <summary>Plugged in, but no route uses it, so it is left free for other programs.</summary>
    Idle,
    Open,
    /// <summary>Windows refused to open it (usually: another program has it).</summary>
    Error,
    /// <summary>A route refers to it but it is not plugged in.</summary>
    Offline,
}

public sealed record DeviceStatus(string Name, bool IsInput, DeviceState State, string? Error);

/// <summary>One line for the MIDI monitor.</summary>
/// <param name="Wires">Active routes from this input when the message arrived (to explain "not routed").</param>
public readonly record struct MonitorEvent(DateTime Time, string Device, int Message, byte[]? SysEx, int RoutedTo, bool Outgoing = false, int Wires = 0);

/// <summary>
/// Owns the open devices and the router. All public methods are meant to be called from the UI thread;
/// MIDI input arrives on driver threads and goes straight into the router.
/// </summary>
public sealed class HubEngine : IDisposable
{
    private readonly MidiRouter _router = new();
    private readonly CcMapper _ccMapper = new();
    private List<CcMap> _ccMaps = new();

    /// <summary>Live CC mappings (set by the CC mapping module; empty while it is off).</summary>
    public void SetCcMaps(IEnumerable<CcMap> maps)
    {
        _ccMaps = maps.Where(m => m.Enabled && m.Output.Length > 0).ToList();
        Apply();
    }

    /// <summary>The last value in and out of a mapping, if it has fired.</summary>
    public (int In, int Out, long When)? CcMapLast(Guid id) => _ccMapper.Last(id);
    private readonly Dictionary<string, MidiInputPort> _inputs = new();
    private readonly Dictionary<string, MidiOutputPort> _outputs = new();
    private readonly Dictionary<string, string> _errors = new();
    private readonly HashSet<string> _heldOutputs = new();
    private readonly HashSet<string> _heldInputs = new();
    private readonly ConcurrentQueue<MonitorEvent> _monitor = new();
    private int _monitorCount;

    public HubEngine(HubConfig config) => Config = config;

    public HubConfig Config { get; private set; }

    public IReadOnlyList<MidiDeviceInfo> AvailableInputs { get; private set; } = Array.Empty<MidiDeviceInfo>();
    public IReadOnlyList<MidiDeviceInfo> AvailableOutputs { get; private set; } = Array.Empty<MidiDeviceInfo>();

    /// <summary>When false, nothing is queued for the monitor.</summary>
    public volatile bool MonitorEnabled = true;

    /// <summary>Also list what is sent to each output.</summary>
    public volatile bool MonitorOutgoing = true;

    /// <summary>Set by the route editor's "Learn" buttons: gets (input name, note) for every note-on.</summary>
    public volatile Action<string, int>? NoteLearner;

    /// <summary>False while the MIDI routing module is switched off: no routes run and no inputs are opened.</summary>
    public bool RoutingEnabled { get; set; } = true;

    public int ActiveRouteCount => _router.ActiveRouteCount;
    public bool IsRouteActive(Guid id) => _router.IsActive(id);

    /// <summary>
    /// Re-reads the device lists from Windows. Ports whose device disappeared or moved are closed.
    /// Returns true if anything changed.
    /// </summary>
    public bool RefreshDevices()
    {
        var inputs = MidiDevices.Inputs();
        var outputs = MidiDevices.Outputs();
        bool changed = !inputs.SequenceEqual(AvailableInputs) || !outputs.SequenceEqual(AvailableOutputs);
        AvailableInputs = inputs;
        AvailableOutputs = outputs;
        if (!changed) return false;

        // A port stays open only if the same name still sits at the same Windows device id.
        foreach (var (name, port) in _inputs.ToList())
        {
            if (!inputs.Contains(port.Device))
            {
                _inputs.Remove(name);
                port.Dispose();
            }
        }

        var goneOutputs = _outputs.Where(kv => !outputs.Contains(kv.Value.Device)).ToList();
        foreach (var (name, _) in goneOutputs) _outputs.Remove(name);
        if (goneOutputs.Count > 0)
        {
            // Take them out of the routing table before closing them.
            _router.Update(RoutingEnabled ? Config.Routes : new List<Route>(), ResolveOutput, n => _inputs.ContainsKey(n));
            foreach (var (_, port) in goneOutputs) port.Dispose();
        }

        _errors.Clear(); // retry devices that failed before; the user may have closed the other program
        Apply();
        return true;
    }

    /// <summary>Opens the devices the current routes need, closes the ones they no longer need, and updates routing.</summary>
    public void Apply()
    {
        var routes = RoutingEnabled ? Config.Routes : new List<Route>();
        var enabled = routes.Where(r => r.Enabled).ToList();
        var neededOutputs = enabled.Select(r => r.Output).ToHashSet();
        neededOutputs.UnionWith(_heldOutputs);
        var neededInputs = Config.OpenAllInputs && RoutingEnabled
            ? AvailableInputs.Select(d => d.Name).ToHashSet()
            : enabled.Select(r => r.Input).ToHashSet();
        neededInputs.UnionWith(_heldInputs);
        neededOutputs.UnionWith(_ccMaps.Select(m => m.Output));
        if (_ccMaps.Any(m => m.Input == null)) neededInputs.UnionWith(AvailableInputs.Select(d => d.Name));
        else neededInputs.UnionWith(_ccMaps.Select(m => m.Input!));

        foreach (var device in AvailableOutputs)
        {
            if (!neededOutputs.Contains(device.Name) || _outputs.ContainsKey(device.Name)) continue;
            var port = new MidiOutputPort(device) { Sent = OnSent };
            try
            {
                port.Open();
                _outputs[device.Name] = port;
                _errors.Remove("out:" + device.Name);
            }
            catch (Exception ex)
            {
                port.Dispose();
                _errors["out:" + device.Name] = ex.Message;
            }
        }

        foreach (var device in AvailableInputs)
        {
            if (!neededInputs.Contains(device.Name) || _inputs.ContainsKey(device.Name)) continue;
            var port = new MidiInputPort(device)
            {
                ShortReceived = OnShort,
                SysExReceived = OnSysEx,
            };
            try
            {
                port.Open();
                _inputs[device.Name] = port;
                _errors.Remove("in:" + device.Name);
            }
            catch (Exception ex)
            {
                port.Dispose();
                _errors["in:" + device.Name] = ex.Message;
            }
        }

        if (!RoutingEnabled) _router.ReleaseAllNotes(); // no notes left hanging when routing stops
        _router.Update(routes, ResolveOutput, n => _inputs.ContainsKey(n));
        _ccMapper.Update(_ccMaps, name => _outputs.TryGetValue(name, out var port) ? port.SendShort : null);

        foreach (var name in _inputs.Keys.Where(n => !neededInputs.Contains(n)).ToList())
        {
            _inputs[name].Dispose();
            _inputs.Remove(name);
        }
        foreach (var name in _outputs.Keys.Where(n => !neededOutputs.Contains(n)).ToList())
        {
            _outputs[name].Dispose();
            _outputs.Remove(name);
        }
    }

    /// <summary>Swaps in a different configuration (e.g. a loaded preset).</summary>
    public void ReplaceConfig(HubConfig config)
    {
        Config = config;
        Apply();
    }

    private IMidiOutputSink? ResolveOutput(string name) => _outputs.GetValueOrDefault(name);

    private void OnShort(MidiInputPort port, int message)
    {
        int routed = _router.RouteShort(port.Name, message);
        routed += _ccMapper.Process(port.Name, message);
        try { ShortArrived?.Invoke(port.Name, message); } catch { /* a listener's bug must not stop MIDI input */ }

        if ((message & 0xF0) == 0x90 && ((message >> 16) & 0x7F) > 0)
            NoteLearner?.Invoke(port.Name, (message >> 8) & 0x7F);

        if (MonitorEnabled)
            Enqueue(new MonitorEvent(DateTime.Now, port.Name, message, null, routed, Wires: _router.RouteCountFor(port.Name)));
    }

    private void OnSent(MidiOutputPort port, int message)
    {
        if (MonitorEnabled && MonitorOutgoing)
            Enqueue(new MonitorEvent(DateTime.Now, port.Name, message, null, 0, Outgoing: true));
    }

    /// <summary>
    /// Plays middle C for 0.6 s on one channel of an output, so you can check the device makes sound
    /// without any routing involved. Opens the port briefly if no route uses it.
    /// Returns null on success, otherwise what went wrong.
    /// </summary>
    public string? SendTestNote(string output, int channel)
    {
        int ch = Math.Clamp(channel, 1, 16) - 1;
        return WithOutput(output,
            port => port.SendShort(0x90 | ch | (60 << 8) | (100 << 16)),
            port => port.SendShort(0x80 | ch | (60 << 8) | (64 << 16)));
    }

    /// <summary>
    /// On all 16 channels: Reset All Controllers, then Volume (CC7) and Expression (CC11) to full.
    /// Fixes an instrument that receives notes but stays silent because a channel's volume is at 0.
    /// </summary>
    public string? ResetControllers(string output) =>
        WithOutput(output, port =>
        {
            for (int ch = 0; ch < 16; ch++)
            {
                port.SendShort(0xB0 | ch | (121 << 8));
                port.SendShort(0xB0 | ch | (7 << 8) | (127 << 16));
                port.SendShort(0xB0 | ch | (11 << 8) | (127 << 16));
            }
        }, null);

    /// <summary>
    /// Keeps an output open even when no route uses it (for a control panel such as the FLOW 8 mixer),
    /// or lets it close again. A route to the same output shares the one open port.
    /// </summary>
    public void HoldOutput(string? output, bool hold)
    {
        if (output == null) return;
        bool changed = hold ? _heldOutputs.Add(output) : _heldOutputs.Remove(output);
        if (changed) Apply();
    }

    /// <summary>Keeps an input open even when no route uses it (e.g. to receive the FLOW 8's settings), or lets it close.</summary>
    public void HoldInput(string? input, bool hold)
    {
        if (input == null) return;
        bool changed = hold ? _heldInputs.Add(input) : _heldInputs.Remove(input);
        if (changed) Apply();
    }

    /// <summary>Every short message received (notes, CCs, clock…), with the input's name. Raised on a MIDI driver thread: keep it quick.</summary>
    public event Action<string, int>? ShortArrived;

    /// <summary>
    /// A direct way to send to an open output from another thread (e.g. a clock), or null if it isn't open.
    /// Keep the output open with <see cref="HoldOutput"/>; after device changes, ask again.
    /// </summary>
    public Action<int>? DirectSender(string output) =>
        _outputs.TryGetValue(output, out var port) ? port.SendShort : null;

    /// <summary>Every SysEx message received, with the input's name. Raised on a MIDI driver thread.</summary>
    public event Action<string, byte[]>? SysExArrived;

    /// <summary>
    /// Sends short messages to an output: through the open port if a route or <see cref="HoldOutput"/>
    /// keeps it open, otherwise by opening it briefly. Returns null on success, otherwise what went wrong.
    /// </summary>
    public string? Send(string output, params int[] messages)
    {
        if (_outputs.TryGetValue(output, out var port))
        {
            foreach (var m in messages) port.SendShort(m);
            return port.LastError;
        }
        if (_errors.TryGetValue("out:" + output, out var error)) return error;
        return WithOutput(output, p => { foreach (var m in messages) p.SendShort(m); }, null);
    }

    /// <summary>
    /// Runs <paramref name="now"/> on an output (opening it briefly if no route uses it),
    /// then <paramref name="after"/> 0.6 s later. Returns null on success, otherwise what went wrong.
    /// </summary>
    private string? WithOutput(string output, Action<MidiOutputPort> now, Action<MidiOutputPort>? after)
    {
        MidiOutputPort? temporary = null;
        if (!_outputs.TryGetValue(output, out var port))
        {
            var device = AvailableOutputs.FirstOrDefault(d => d.Name == output);
            if (device == null) return "the device is not connected";
            temporary = new MidiOutputPort(device) { Sent = OnSent };
            try
            {
                temporary.Open();
            }
            catch (Exception ex)
            {
                temporary.Dispose();
                return ex.Message;
            }
            port = temporary;
        }

        now(port);
        var error = port.LastError;
        var p = port;
        _ = Task.Run(async () =>
        {
            await Task.Delay(600);
            after?.Invoke(p);
            temporary?.Dispose();
        });
        return error;
    }

    private void OnSysEx(MidiInputPort port, byte[] data)
    {
        int routed = _router.RouteSysEx(port.Name, data);
        try { SysExArrived?.Invoke(port.Name, data); } catch { /* a listener's bug must not stop MIDI input */ }
        // The FLOW 8 sends a 3 KB settings copy every couple of seconds while syncing: keep it out of the monitor.
        if (MonitorEnabled && !Core.Flow8Dump.IsDump(data))
            Enqueue(new MonitorEvent(DateTime.Now, port.Name, 0xF0, data, routed, Wires: _router.RouteCountFor(port.Name)));
    }

    private void Enqueue(MonitorEvent e)
    {
        // Bounded so a clock flood with the window minimized can't grow memory forever.
        if (Interlocked.Increment(ref _monitorCount) > 5000)
        {
            Interlocked.Decrement(ref _monitorCount);
            return;
        }
        _monitor.Enqueue(e);
    }

    public IEnumerable<MonitorEvent> DrainMonitor(int max = 2000)
    {
        for (int i = 0; i < max && _monitor.TryDequeue(out var e); i++)
        {
            Interlocked.Decrement(ref _monitorCount);
            yield return e;
        }
    }

    /// <summary>Releases held notes, then sends All Notes Off, All Sound Off and Sustain Off on every channel of every open output.</summary>
    public void Panic()
    {
        _router.ReleaseAllNotes();
        foreach (var port in _outputs.Values)
        {
            for (int ch = 0; ch < 16; ch++)
            {
                port.SendShort(0xB0 | ch | (64 << 8));       // sustain off
                port.SendShort(0xB0 | ch | (123 << 8));      // all notes off
                port.SendShort(0xB0 | ch | (120 << 8));      // all sound off
            }
        }
    }

    public long InputActivity(string name) => _inputs.TryGetValue(name, out var p) ? p.LastActivity : 0;
    public long OutputActivity(string name) => _outputs.TryGetValue(name, out var p) ? p.LastActivity : 0;

    public DeviceStatus InputStatus(string name)
    {
        if (_inputs.ContainsKey(name)) return new(name, true, DeviceState.Open, null);
        if (_errors.TryGetValue("in:" + name, out var err)) return new(name, true, DeviceState.Error, err);
        return AvailableInputs.Any(d => d.Name == name)
            ? new(name, true, DeviceState.Idle, null)
            : new(name, true, DeviceState.Offline, null);
    }

    public DeviceStatus OutputStatus(string name)
    {
        if (_outputs.TryGetValue(name, out var open))
        {
            return open.LastError is { } sendError
                ? new(name, false, DeviceState.Error, "sending failed: " + sendError)
                : new(name, false, DeviceState.Open, null);
        }
        if (_errors.TryGetValue("out:" + name, out var err)) return new(name, false, DeviceState.Error, err);
        return AvailableOutputs.Any(d => d.Name == name)
            ? new(name, false, DeviceState.Idle, null)
            : new(name, false, DeviceState.Offline, null);
    }

    /// <summary>Plugged-in inputs plus any unplugged ones that routes still refer to.</summary>
    public List<string> AllInputNames() =>
        AvailableInputs.Select(d => d.Name)
            .Concat(Config.Routes.Select(r => r.Input).Where(n => n.Length > 0))
            .Distinct().ToList();

    /// <summary>Every device name, inputs and outputs, plugged in or remembered.</summary>
    public List<string> AllDeviceNames() => AllInputNames().Concat(AllOutputNames()).Distinct().ToList();

    /// <summary>Key for a port's colour and icon: see <see cref="DeviceStyles.KeyFor"/>.</summary>
    public string StyleKey(string boardKey) => DeviceStyles.KeyFor(boardKey, AllDeviceNames());

    public List<string> AllOutputNames() =>
        AvailableOutputs.Select(d => d.Name)
            .Concat(Config.Routes.Select(r => r.Output).Where(n => n.Length > 0))
            .Distinct().ToList();

    public void Dispose()
    {
        NoteLearner = null;
        try { _router.ReleaseAllNotes(); } catch { }
        _router.Clear();
        foreach (var p in _inputs.Values) p.Dispose();
        foreach (var p in _outputs.Values) p.Dispose();
        _inputs.Clear();
        _outputs.Clear();
    }
}
