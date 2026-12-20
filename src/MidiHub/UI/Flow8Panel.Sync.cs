using MidiHub.Core;
using MidiHub.Midi;

namespace MidiHub.UI;

/// <summary>
/// "Follow the mixer": every few seconds, ask the FLOW 8 over Bluetooth for a copy of its settings
/// (it arrives on the USB MIDI input) and move the panel's controls to match.
/// The mixer never announces a change on its own, so this is the closest to live it can get.
/// </summary>
internal sealed partial class Flow8Panel
{
    private static readonly (string Text, int Seconds)[] SyncChoices =
    {
        ("Off", 0), ("every 2 seconds", 2), ("every 5 seconds", 5), ("every 30 seconds", 30), ("every 2 minutes", 120),
    };

    /// <summary>How to put a value from the mixer on each control, by settings key.</summary>
    private readonly Dictionary<string, Action<int>> _setters = new();

    /// <summary>The control for each settings key (to make it read-only when it can't be sent).</summary>
    private readonly Dictionary<string, Control> _controls = new();

    /// <summary>Bluetooth only: the fader byte last sent per control, and the learned byte ↔ value scale.</summary>
    private readonly Dictionary<string, byte> _sentBytes = new();
    private readonly Dictionary<string, Flow8LevelMap> _levelMaps = new();
    private readonly Dictionary<string, bool> _corrected = new();

    private readonly Flow8BluetoothDump _assembler = new();
    private readonly object _assemblerLock = new();
    private bool _bluetoothOnlyShown;

    /// <summary>Values sent from the panel that the next settings copy should show back.</summary>
    private readonly Dictionary<string, (int Value, DateTime When)> _awaitingReadBack = new();
    private readonly Dictionary<string, int> _mismatches = new();
    private readonly Dictionary<string, DateTime> _lastTouched = new();

    private readonly Flow8Bluetooth _bluetooth = new();
    private readonly System.Windows.Forms.Timer _syncTimer = new();
    private readonly ComboBox _syncBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    private readonly Button _syncNow = new() { Text = "Read from mixer now", AutoSize = true, Height = 27 };
    private readonly Label _syncStatus = new() { AutoSize = true, Padding = new Padding(0, 6, 0, 0) };

    private Dictionary<string, int>? _lastRead;
    private string? _input;
    private bool _applyingFromMixer;
    private bool _connecting;
    private bool _syncHooked;
    private int _requestsWithoutAnswer;
    private DateTime _nextConnectTry;
    private CancellationTokenSource _cancel = new();

    private Control BuildSyncBar()
    {
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, Padding = new Padding(10, 4, 10, 0), WrapContents = false };
        bar.Controls.Add(new Label { Text = "Follow the mixer (Bluetooth):", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
        foreach (var (text, _) in SyncChoices) _syncBox.Items.Add(text);
        int current = Array.FindIndex(SyncChoices, c => c.Seconds == _engine.Config.Flow8SyncSeconds);
        _syncBox.SelectedIndex = current >= 0 ? current : 0;
        _syncBox.SelectedIndexChanged += (_, _) =>
        {
            _engine.Config.Flow8SyncSeconds = SyncChoices[Math.Max(0, _syncBox.SelectedIndex)].Seconds;
            _save();
            UpdateSync();
        };
        _syncNow.Click += (_, _) => SyncTick(manual: true);
        bar.Controls.Add(_syncBox);
        bar.Controls.Add(_syncNow);
        bar.Controls.Add(_syncStatus);

        _syncTimer.Tick += (_, _) => SyncTick(manual: false);
        _bluetooth.Lost += () =>
        {
            if (!IsHandleCreated) return;
            BeginInvoke(() =>
            {
                SetSyncStatus("Bluetooth connection lost; reconnecting…", error: true);
                SelectOutput(_output);
            });
        };
        _bluetooth.Notified += OnNotification;
        return bar;
    }

    /// <summary>Starts or stops following the mixer to match the module switch, the setting and the connected ports.</summary>
    private void UpdateSync()
    {
        // The settings copy comes in on the FLOW 8's USB MIDI input: keep it open while the module is on.
        var input = _active ? _engine.AvailableInputs.Select(d => d.Name).FirstOrDefault(Flow8.IsFlow8) : null;
        if (input != _input)
        {
            _engine.HoldInput(_input, false);
            _input = input;
            _engine.HoldInput(_input, true);
        }
        if (!_syncHooked && _active)
        {
            _engine.SysExArrived += OnSysEx;
            _syncHooked = true;
        }

        int seconds = _engine.Config.Flow8SyncSeconds;
        if (!_active || seconds <= 0)
        {
            _syncTimer.Stop();
            StopBluetooth();
            SetSyncStatus(_active ? "Off: the panel shows what it last sent." : "", error: false);
            return;
        }

        _syncTimer.Interval = seconds * 1000;
        if (!_syncTimer.Enabled)
        {
            _syncTimer.Start();
            SyncTick(manual: false);
        }
    }

    private void StopBluetooth()
    {
        _cancel.Cancel();
        _cancel = new CancellationTokenSource();
        _bluetooth.Close();
        _lastRead = null;
        _requestsWithoutAnswer = 0;
        if (_active) SelectOutput(_output);
    }

    private async void SyncTick(bool manual)
    {
        if (!_active || _connecting) return;

        try
        {
            if (!_bluetooth.Connected)
            {
                if (!manual && DateTime.Now < _nextConnectTry) return;
                _connecting = true;
                SetSyncStatus("Looking for the FLOW 8 over Bluetooth…", error: false);
                await _bluetooth.ConnectAsync(_cancel.Token);
                _lastRead = null;
                _requestsWithoutAnswer = 0;
                SetSyncStatus($"Connected to {_bluetooth.Name ?? "FLOW 8"} over Bluetooth.", error: false);
                SelectOutput(_output); // refresh the USB/Bluetooth status line and which controls can be sent
                if (_input == null && !_bluetooth.Listening)
                {
                    SetSyncStatus("Connected, but this PC's Bluetooth won't pass on the mixer's messages, so without USB the "
                                  + "panel can't follow it. Faders 1–6 can still be moved.", error: true);
                }
            }

            lock (_assemblerLock) _assembler.Clear();
            await _bluetooth.RequestSettingsAsync();
            if (++_requestsWithoutAnswer >= 4)
            {
                var log = WriteBluetoothLog();
                SetSyncStatus(_input != null
                    ? "Asked over Bluetooth, but no settings arrived on USB. Is this the same FLOW 8 on both?"
                    : $"Asked over Bluetooth, but couldn't read the mixer's answer. Please send this file so it can be fixed: {log}",
                    error: true);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _bluetooth.Close();
            _nextConnectTry = DateTime.Now.AddSeconds(15);
            SetSyncStatus(ex.Message + " Retrying in 15 s.", error: true);
        }
        finally
        {
            _connecting = false;
        }
    }

    /// <summary>Bluetooth thread: collect the pieces of a settings copy; hand a complete one to the UI thread.</summary>
    private void OnNotification(byte[] packet)
    {
        byte[]? dump;
        lock (_assemblerLock)
        {
            _lastPackets.Add(packet);
            if (_lastPackets.Count > 400) _lastPackets.RemoveAt(0);
            dump = _assembler.Add(packet);
        }
        if (dump == null || !IsHandleCreated) return;
        try { BeginInvoke(() => ApplySettings(dump)); } catch (InvalidOperationException) { }
    }

    private readonly List<byte[]> _lastPackets = new();

    /// <summary>Saves the last Bluetooth packets from the mixer so an unreadable answer can be looked at.</summary>
    private string WriteBluetoothLog()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Music Hub", "flow8-bluetooth.log");
        try
        {
            List<byte[]> packets;
            lock (_assemblerLock) packets = _lastPackets.ToList();
            var lines = new List<string>
            {
                $"Music Hub {Application.ProductVersion} · FLOW 8 Bluetooth log · {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
                $"Notifications on: {_bluetooth.Listening} · USB input: {_input ?? "none"} · packets: {packets.Count}",
            };
            lines.AddRange(packets.Select(p => Convert.ToHexString(p)));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllLines(path, lines);
        }
        catch
        {
            // The status line still explains what went wrong.
        }
        return path;
    }

    /// <summary>
    /// Sends a control's value: over USB when connected, otherwise over Bluetooth if its command is known.
    /// </summary>
    private void SendControl(string key, int value, int usbMessage)
    {
        if (_output != null || !_bluetooth.Connected || Flow8BluetoothDump.CommandFor(key) is not { } command)
        {
            Send(usbMessage);
            return;
        }
        if (!_levelMaps.TryGetValue(key, out var map)) _levelMaps[key] = map = new Flow8LevelMap();
        byte b = map.ToByte(value);
        _sentBytes[key] = b;
        _corrected[key] = false;
        _bluetooth.QueueParameter(command.Strip, command.Parameter, b);
    }

    /// <summary>Bluetooth only: controls without a known Bluetooth command show the mixer's value but can't be changed.</summary>
    private void UpdateTransport()
    {
        bool bluetoothOnly = _output == null && _bluetooth.Connected;
        if (bluetoothOnly == _bluetoothOnlyShown) return;
        _bluetoothOnlyShown = bluetoothOnly;
        foreach (var (key, control) in _controls)
        {
            bool locked = bluetoothOnly && Flow8BluetoothDump.CommandFor(key) == null;
            switch (control)
            {
                case ParamBar bar:
                    bar.ReadOnly = locked;
                    break;
                case CheckBox box:
                    box.AutoCheck = !locked;
                    box.Cursor = locked ? Cursors.Default : Cursors.Hand;
                    break;
                default:
                    control.Enabled = !locked;
                    break;
            }
        }
    }

    /// <summary>MIDI driver thread: pass the FLOW 8's settings copy to the UI thread.</summary>
    private void OnSysEx(string input, byte[] data)
    {
        if (input != _input || !Flow8Dump.IsDump(data) || !IsHandleCreated) return;
        try { BeginInvoke(() => ApplySettings(data)); } catch (InvalidOperationException) { }
    }

    private void ApplySettings(byte[] data)
    {
        if (!_active) return;
        _requestsWithoutAnswer = 0;
        var now = DateTime.Now;
        var read = Flow8Dump.Read(data);
        var skip = _engine.Config.Flow8SyncSkip;
        bool saveNeeded = CheckReadBack(read, now, skip);

        // The first copy after connecting sets everything; after that, only what changed on the mixer.
        bool first = _lastRead == null;
        int moved = 0;
        _applyingFromMixer = true;
        try
        {
            foreach (var (key, value) in read)
            {
                if (skip.Contains(key) || !_setters.TryGetValue(key, out var set)) continue;
                if (_awaitingReadBack.ContainsKey(key)) continue;
                if (_lastTouched.TryGetValue(key, out var touched) && (now - touched).TotalSeconds < 2) continue; // being dragged
                if (!first && _lastRead!.TryGetValue(key, out var previous) && previous == value) continue;
                if (_engine.Config.Flow8.TryGetValue(key, out var shown) && shown == value) continue;
                set(value);
                _engine.Config.Flow8[key] = value;
                moved++;
            }
        }
        finally
        {
            _applyingFromMixer = false;
        }
        _lastRead = read;
        if (moved > 0 || saveNeeded) _save();

        SetSyncStatus($"Following the mixer · updated {now:HH:mm:ss}" + (moved > 0 ? $" ({moved} changed)" : ""), error: false);
    }

    /// <summary>
    /// Compares what the panel recently sent with what the mixer now reports. A control that disagrees twice
    /// in a row is read from the wrong place in the settings copy and is no longer synced.
    /// </summary>
    private bool CheckReadBack(Dictionary<string, int> read, DateTime now, HashSet<string> skip)
    {
        bool changed = false;
        foreach (var (key, (sent, when)) in _awaitingReadBack.ToList())
        {
            double age = (now - when).TotalSeconds;
            if (age < 0.4) continue; // this copy may have been asked for before the change
            if (!read.TryGetValue(key, out var back) || age > 15)
            {
                _awaitingReadBack.Remove(key);
                continue;
            }
            if (_sentBytes.TryGetValue(key, out var sentByte))
            {
                // Sent over Bluetooth: learn the fader scale; correct once if it landed off target.
                _sentBytes.Remove(key);
                var map = _levelMaps[key];
                map.Learn(sentByte, back);
                _awaitingReadBack.Remove(key);
                if (!Flow8Dump.Matches(sent, back) && !_corrected.GetValueOrDefault(key)
                    && Flow8BluetoothDump.CommandFor(key) is { } command && _bluetooth.Connected)
                {
                    _corrected[key] = true;
                    byte better = map.ToByte(sent);
                    _sentBytes[key] = better;
                    _awaitingReadBack[key] = (sent, now);
                    _bluetooth.QueueParameter(command.Strip, command.Parameter, better);
                }
                continue;
            }
            if (Flow8Dump.Matches(sent, back))
            {
                _awaitingReadBack.Remove(key);
                _mismatches.Remove(key);
                continue;
            }
            if (_mismatches.TryGetValue(key, out var count) && count >= 1)
            {
                _awaitingReadBack.Remove(key);
                _mismatches.Remove(key);
                changed |= skip.Add(key);
            }
            else
            {
                _mismatches[key] = 1;
            }
        }
        return changed;
    }

    /// <summary>The user changed a control on the panel (and it was sent to the mixer).</summary>
    private void UserChanged(string key, int value)
    {
        var now = DateTime.Now;
        _lastTouched[key] = now;
        if ((_engine.Config.Flow8SyncSeconds > 0 && !_engine.Config.Flow8SyncSkip.Contains(key)) || _sentBytes.ContainsKey(key))
            _awaitingReadBack[key] = (value, now);
        if (_lastRead != null) _lastRead[key] = value; // so the old value in the next copy isn't taken as a mixer change
    }

    private void SetSyncStatus(string text, bool error)
    {
        _syncStatus.Text = text;
        _syncStatus.ForeColor = error ? Theme.Error : Theme.SubText;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _syncTimer.Dispose();
            if (_syncHooked) _engine.SysExArrived -= OnSysEx;
            _cancel.Cancel();
            _bluetooth.Dispose();
        }
        base.Dispose(disposing);
    }
}
