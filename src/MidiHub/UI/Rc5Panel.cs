using System.Diagnostics;
using MidiHub.Core;
using MidiHub.Midi;

namespace MidiHub.UI;

/// <summary>
/// The BOSS RC-5 Loop Station module: pads for the functions assigned to CC 80–87 on the RC-5, start/stop,
/// memory select, and a MIDI clock with tap tempo. Pads can also be pressed from a footswitch or a key on
/// any MIDI input. Shows the tempo, play state and memory the RC-5 reports, if it sends them.
/// </summary>
internal sealed class Rc5Panel : UserControl, IModulePage
{
    private static readonly Color PadColor = Color.FromArgb(46, 52, 66);
    private static readonly Color PadDown = Color.FromArgb(79, 140, 255);
    private static readonly Color StartColor = Color.FromArgb(46, 140, 80);

    private readonly HubEngine _engine;
    private readonly Action _save;
    private readonly ComboBox _outputBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
    private readonly ComboBox _inputBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
    private readonly Label _status = new() { AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
    private readonly NumericUpDown _channel = new() { Minimum = 1, Maximum = 16, Width = 50 };
    private readonly ComboBox _firstProgram = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 70 };
    private readonly CheckBox _sendRelease = new() { Text = "Send CC 0 on release", AutoSize = true };
    private readonly List<Button> _padButtons = new();
    private readonly Label _memory = new() { TextAlign = ContentAlignment.MiddleCenter };
    private readonly NumericUpDown _bpm = new() { Minimum = Rc5.MinBpm, Maximum = Rc5.MaxBpm, DecimalPlaces = 1, Increment = 1, Width = 80 };
    private readonly CheckBox _sendClock = new() { Text = "Send MIDI clock to the RC-5", AutoSize = true };
    private readonly Button _tap = new() { Text = "Tap tempo", Size = new Size(140, 44) };
    private readonly Label _fromRc5 = new() { AutoSize = true };
    private readonly MidiClock _clock = new();
    private readonly List<double> _taps = new();
    private readonly Stopwatch _watch = Stopwatch.StartNew();

    private Rc5Settings Settings => _engine.Config.Rc5;

    private bool _active;
    private bool _filling;
    private string? _output;
    private string? _input;
    private volatile Action<int>? _sender;
    private volatile string? _listenInput;
    private Rc5Pad? _learning;
    private HashSet<string> _triggers = new();

    // Incoming clock from the RC-5 (driver thread)
    private double _lastTick;
    private double _tickAverage;
    private volatile bool _rc5Playing;
    private volatile int _rc5Memory;
    private long _lastClockSeen;

    public Rc5Panel(HubEngine engine, Action save)
    {
        _engine = engine;
        _save = save;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;

        var ports = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(10, 8, 10, 0), WrapContents = false };
        ports.Controls.Add(new Label { Text = "RC-5 MIDI port:", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
        ports.Controls.Add(_outputBox);
        ports.Controls.Add(new Label { Text = "  From RC-5:", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
        ports.Controls.Add(_inputBox);
        ports.Controls.Add(_status);

        var options = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, Padding = new Padding(10, 4, 10, 0), WrapContents = false };
        options.Controls.Add(new Label { Text = "Channel (RC-5 RX CTL CH):", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
        options.Controls.Add(_channel);
        options.Controls.Add(new Label { Text = "   Memory 1 = program", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
        _firstProgram.Items.AddRange(new object[] { "0", "1" });
        options.Controls.Add(_firstProgram);
        options.Controls.Add(new Label { Text = "  ", AutoSize = true });
        options.Controls.Add(_sendRelease);

        var hint = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 54,
            Padding = new Padding(10, 2, 10, 2),
            ForeColor = SystemColors.GrayText,
            Text = "On the RC-5 (SETUP): CONTROL → set CC#80…87 FUNC to the functions on the pads, RX CTL CH to the channel above; "
                 + "MIDI → SYNC CLOCK = AUTO to follow the clock from here; PC OUT and CLOCK OUT on to see its memory and tempo here. "
                 + "Right-click a pad to change its function or to press it from a footswitch or key.",
        };

        var content = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        content.Controls.Add(BuildMain());

        Controls.Add(content);
        Controls.Add(hint);
        Controls.Add(options);
        Controls.Add(ports);

        // Only the top bars get the standard theme: the pads and transport keep their own colours.
        Theme.Apply(ports);
        Theme.Apply(options);
        _bpm.BackColor = Theme.Surface2;
        _bpm.ForeColor = Theme.Text;
        _sendClock.ForeColor = Theme.Text;
        _sendClock.FlatStyle = FlatStyle.Flat;
        hint.ForeColor = Theme.SubText;
        content.BackColor = Theme.Background;
        Theme.StyleButton(_tap, Color.FromArgb(120, 80, 200));

        LoadSettings();
        _outputBox.SelectedIndexChanged += (_, _) => { if (!_filling) SelectPorts(); };
        _inputBox.SelectedIndexChanged += (_, _) => { if (!_filling) SelectPorts(); };
        _channel.ValueChanged += (_, _) => { if (!_filling) { Settings.Channel = (int)_channel.Value; _save(); } };
        _firstProgram.SelectedIndexChanged += (_, _) => { if (!_filling) { Settings.FirstProgram = _firstProgram.SelectedIndex; _save(); } };
        _sendRelease.CheckedChanged += (_, _) => { if (!_filling) { Settings.SendRelease = _sendRelease.Checked; _save(); } };
        _bpm.ValueChanged += (_, _) =>
        {
            if (_filling) return;
            Settings.Bpm = (double)_bpm.Value;
            _clock.Bpm = Settings.Bpm;
            _save();
        };
        _sendClock.CheckedChanged += (_, _) =>
        {
            if (_filling) return;
            Settings.SendClock = _sendClock.Checked;
            _save();
            UpdateClock();
        };

        var refresh = new System.Windows.Forms.Timer { Interval = 250 };
        refresh.Tick += (_, _) => ShowFromRc5();
        refresh.Start();
        Disposed += (_, _) => refresh.Dispose();
    }

    private void LoadSettings()
    {
        _filling = true;
        _channel.Value = Settings.Channel;
        _firstProgram.SelectedIndex = Settings.FirstProgram;
        _sendRelease.Checked = Settings.SendRelease;
        _bpm.Value = (decimal)Settings.Bpm;
        _clock.Bpm = Settings.Bpm;
        _sendClock.Checked = Settings.SendClock;
        _memory.Text = Settings.Memory.ToString("00");
        _filling = false;
        RefreshPads();
    }

    // ---- layout ------------------------------------------------------------------------------

    private Control BuildMain()
    {
        var root = new FlowLayoutPanel
        {
            Location = new Point(10, 10),
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Theme.Background,
        };

        // Transport + memory + tempo
        var top = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Background, Margin = new Padding(0, 0, 0, 12) };

        var start = BigButton("▶  START", StartColor, 160);
        start.Click += (_, _) => SendRealtime(Rc5.Start, "Start (all tracks)");
        var stop = BigButton("■  STOP", Theme.Danger, 160);
        stop.Click += (_, _) => SendRealtime(Rc5.Stop, "Stop");
        top.Controls.Add(Group("Transport", 350, start, stop));

        var prev = BigButton("◀", PadColor, 56);
        prev.Click += (_, _) => SelectMemory(Settings.Memory - 1);
        var next = BigButton("▶", PadColor, 56);
        next.Click += (_, _) => SelectMemory(Settings.Memory + 1);
        _memory.Size = new Size(110, 64);
        _memory.Font = new Font(Font.FontFamily, 28f, FontStyle.Bold);
        _memory.BackColor = Theme.Surface2;
        _memory.ForeColor = Theme.Text;
        _memory.Cursor = Cursors.Hand;
        _memory.Click += (_, _) =>
        {
            var answer = InputDialog.Show(this, "RC-5 memory", "Memory (1–99):", Settings.Memory.ToString());
            if (int.TryParse(answer, out var m)) SelectMemory(m);
        };
        top.Controls.Add(Group("Memory", 260, prev, _memory, next));

        _tap.Click += (_, _) => Tap();
        var tempo = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Surface };
        var bpmRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Surface };
        bpmRow.Controls.Add(new Label { Text = "BPM", AutoSize = true, Padding = new Padding(0, 6, 4, 0), ForeColor = Theme.Text });
        bpmRow.Controls.Add(_bpm);
        bpmRow.Controls.Add(_tap);
        tempo.Controls.Add(bpmRow);
        tempo.Controls.Add(_sendClock);
        top.Controls.Add(Group("Tempo (MIDI clock)", 330, tempo));
        root.Controls.Add(top);

        _fromRc5.ForeColor = Theme.SubText;
        _fromRc5.Margin = new Padding(0, 0, 0, 10);
        root.Controls.Add(_fromRc5);

        // Pads
        var pads = new TableLayoutPanel { ColumnCount = 4, RowCount = 2, AutoSize = true, BackColor = Theme.Background };
        for (int i = 0; i < 8; i++)
        {
            int index = i;
            var b = new Button { Size = new Size(220, 96), Margin = new Padding(0, 0, 10, 10), TextAlign = ContentAlignment.MiddleCenter };
            Theme.StyleButton(b, PadColor);
            b.Font = new Font(Font.FontFamily, 12f, FontStyle.Bold);
            b.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) PressPad(index, down: true); };
            b.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) PressPad(index, down: false); };
            b.KeyDown += (_, e) => { if (e.KeyCode == Keys.Space) PressPad(index, down: true); };
            b.KeyUp += (_, e) => { if (e.KeyCode == Keys.Space) PressPad(index, down: false); };
            b.MouseUp += (_, e) => { if (e.Button == MouseButtons.Right) ShowPadMenu(index, b); };
            _padButtons.Add(b);
            pads.Controls.Add(b, i % 4, i / 4);
        }
        root.Controls.Add(Group("Pads (CC 80–87)", 940, pads));
        return root;
    }

    private static Button BigButton(string text, Color color, int width)
    {
        var b = new Button { Text = text, Size = new Size(width, 64), Margin = new Padding(0, 0, 8, 0) };
        Theme.StyleButton(b, color);
        b.Font = new Font(Control.DefaultFont.FontFamily, 13f, FontStyle.Bold);
        return b;
    }

    private static Control Group(string title, int width, params Control[] children)
    {
        var box = new FlowLayoutPanel
        {
            AutoSize = true,
            MinimumSize = new Size(width, 0),
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Theme.Surface,
            Padding = new Padding(10, 6, 10, 10),
            Margin = new Padding(0, 0, 12, 0),
        };
        box.Controls.Add(new Label
        {
            Text = title.ToUpperInvariant(),
            AutoSize = true,
            ForeColor = Theme.SubText,
            Font = new Font(Control.DefaultFont.FontFamily, 7.5f, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 6),
        });
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Surface };
        row.Controls.AddRange(children);
        box.Controls.Add(row);
        return box;
    }

    private void RefreshPads()
    {
        for (int i = 0; i < _padButtons.Count; i++)
        {
            var pad = i < Settings.Pads.Count ? Settings.Pads[i] : null;
            var b = _padButtons[i];
            b.Visible = pad != null;
            if (pad == null) continue;
            string function = string.IsNullOrWhiteSpace(pad.Function) ? "(not assigned)" : pad.Function;
            string trigger = pad.Trigger != null ? $"\n⚡ {TriggerText(pad.Trigger)}" : "";
            b.Text = $"{function}\nCC {pad.Cc}{trigger}";
        }
        _triggers = Settings.Pads.Where(p => p.Trigger != null).Select(p => p.Trigger!).ToHashSet();
    }

    private static string TriggerText(string trigger)
    {
        var parts = trigger.Split('|');
        if (parts.Length != 3) return trigger;
        int status = Convert.ToInt32(parts[1], 16);
        string what = (status & 0xF0) switch
        {
            0x90 => $"note {parts[2]}",
            0xB0 => $"CC {parts[2]}",
            0xC0 => $"program {parts[2]}",
            _ => parts[2],
        };
        return $"{what} ch {(status & 0x0F) + 1} · {parts[0]}";
    }

    // ---- module lifecycle --------------------------------------------------------------------

    public void SetActive(bool active)
    {
        if (active == _active) return;
        _active = active;
        if (active)
        {
            _engine.ShortArrived += OnShort;
            DevicesChanged();
        }
        else
        {
            _engine.ShortArrived -= OnShort;
            _clock.Stop();
            _engine.HoldOutput(_output, false);
            _engine.HoldInput(_input, false);
            _output = _input = null;
            _sender = null;
            _listenInput = null;
        }
    }

    public void DevicesChanged()
    {
        if (!_active) return;
        var outs = _engine.AvailableOutputs.Select(d => d.Name).ToList();
        var ins = _engine.AvailableInputs.Select(d => d.Name).ToList();
        string? wantOut = Pick(outs, _output ?? Settings.Output);
        string? wantIn = Pick(ins, _input ?? Settings.Input);

        _filling = true;
        Fill(_outputBox, outs, wantOut, allowNone: false);
        Fill(_inputBox, ins, wantIn, allowNone: true);
        _filling = false;
        SelectPorts();
    }

    private static string? Pick(List<string> names, string? saved) =>
        saved != null && names.Contains(saved) ? saved : names.FirstOrDefault(Rc5.IsRc5);

    private static void Fill(ComboBox box, List<string> names, string? selected, bool allowNone)
    {
        box.Items.Clear();
        if (allowNone) box.Items.Add("(none)");
        foreach (var n in names.OrderBy(n => Rc5.IsRc5(n) ? 0 : 1)) box.Items.Add(n);
        box.SelectedItem = selected != null && box.Items.Contains(selected) ? selected : allowNone ? "(none)" : null;
    }

    private void SelectPorts()
    {
        if (!_active) return;
        var output = _outputBox.SelectedItem as string;
        var input = _inputBox.SelectedItem as string;
        if (input == "(none)") input = null;

        if (output != _output)
        {
            _engine.HoldOutput(_output, false);
            _output = output;
            _engine.HoldOutput(_output, true);
            if (output != null) Settings.Output = output;
        }
        if (input != _input)
        {
            _engine.HoldInput(_input, false);
            _input = input;
            _engine.HoldInput(_input, true);
            Settings.Input = input;
            _tickAverage = 0;
        }
        _listenInput = _input;
        _sender = _output != null ? _engine.DirectSender(_output) : null;
        _save();
        UpdateClock();

        if (_output == null)
            SetStatus("RC-5 not found: connect it by USB (or a USB-MIDI cable to its MIDI jacks) and pick its port.", error: true);
        else if (_engine.OutputStatus(_output) is { State: DeviceState.Error } bad)
            SetStatus($"Can't use {_output}: {bad.Error}", error: true);
        else
            SetStatus(Rc5.IsRc5(_output) ? "Ready." : "Ready (this port's name doesn't look like an RC-5).", error: false);
    }

    private bool _clockModuleOn;

    /// <summary>
    /// While the MIDI clock module is on it sends the clock (tick the RC-5 there), so this page doesn't send
    /// a second one.
    /// </summary>
    public bool ClockModuleOn
    {
        get => _clockModuleOn;
        set
        {
            _clockModuleOn = value;
            _sendClock.Enabled = !value;
            _sendClock.Text = value ? "MIDI clock module sends the clock (tick the RC-5 there)" : "Send MIDI clock to the RC-5";
            UpdateClock();
        }
    }

    private void UpdateClock()
    {
        if (_active && Settings.SendClock && !_clockModuleOn && _output != null) _clock.Start(() => _sender);
        else _clock.Stop();
    }

    // ---- sending -----------------------------------------------------------------------------

    private string? Send(int message, string what)
    {
        if (_output == null)
        {
            SetStatus("Not sent: pick the RC-5's MIDI port first.", error: true);
            return "the RC-5's MIDI port isn't chosen";
        }
        var error = _engine.Send(_output, message);
        SetStatus(error == null ? $"Sent: {what}" : $"Could not send: {error}", error != null);
        return error;
    }

    private void SendRealtime(int status, string what) => Send(status, what);

    private void PressPad(int index, bool down)
    {
        if (index >= Settings.Pads.Count) return;
        var pad = Settings.Pads[index];
        var b = _padButtons[index];
        Theme.StyleButton(b, down ? PadDown : PadColor);
        if (!down && !Settings.SendRelease) return;
        Send(Rc5.Press(Settings.Channel, pad.Cc, down), down ? $"{(pad.Function == "" ? "CC " + pad.Cc : pad.Function)}" : $"CC {pad.Cc} released");
    }

    /// <summary>Selects an RC-5 memory (also used by scenes). Returns null if sent, otherwise what went wrong.</summary>
    public string? SelectMemory(int memory)
    {
        memory = Math.Clamp(memory, 1, Rc5.Memories);
        Settings.Memory = memory;
        _memory.Text = memory.ToString("00");
        _save();
        return Send(Rc5.Memory(Settings.Channel, memory, Settings.FirstProgram), $"memory {memory}");
    }

    private void Tap()
    {
        double now = _watch.Elapsed.TotalSeconds;
        if (_taps.Count > 0 && now - _taps[^1] > 2) _taps.Clear();
        _taps.Add(now);
        if (_taps.Count > 6) _taps.RemoveAt(0);
        if (Rc5.BpmFromTaps(_taps) is { } bpm) _bpm.Value = (decimal)Math.Round(bpm, 1);
    }

    // ---- pad menu / learn ------------------------------------------------------------------------

    private void ShowPadMenu(int index, Control at)
    {
        var pad = Settings.Pads[index];
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripLabel($"Pad CC {pad.Cc}") { Font = new Font(Font, FontStyle.Bold) });
        var function = new ToolStripMenuItem("Function (as set on the RC-5)");
        foreach (var f in Rc5.Functions.Append(""))
        {
            string name = f;
            function.DropDownItems.Add(new ToolStripMenuItem(name == "" ? "(not assigned)" : name, null, (_, _) =>
            {
                pad.Function = name;
                _save();
                RefreshPads();
            }) { Checked = pad.Function == name });
        }
        function.DropDownItems.Add("Other…", null, (_, _) =>
        {
            var text = InputDialog.Show(this, "Pad function", "Name shown on the pad:", pad.Function);
            if (text == null) return;
            pad.Function = text.Trim();
            _save();
            RefreshPads();
        });
        menu.Items.Add(function);

        var cc = new ToolStripMenuItem("Controller number");
        for (int n = Rc5.FirstCc; n <= Rc5.LastCc; n++)
        {
            int number = n;
            cc.DropDownItems.Add(new ToolStripMenuItem($"CC {number}", null, (_, _) => { pad.Cc = number; _save(); RefreshPads(); })
            {
                Checked = pad.Cc == number,
            });
        }
        menu.Items.Add(cc);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Press from a footswitch or key… (learn)", null, (_, _) =>
        {
            _learning = pad;
            SetStatus($"Press the footswitch, pedal or key that should press \"{(pad.Function == "" ? "CC " + pad.Cc : pad.Function)}\"…", error: false);
        });
        if (pad.Trigger != null)
            menu.Items.Add("Forget footswitch / key", null, (_, _) => { pad.Trigger = null; _save(); RefreshPads(); });
        menu.Show(at, new Point(at.Width / 2, at.Height / 2));
    }

    // ---- incoming MIDI (driver thread) -----------------------------------------------------------

    private void OnShort(string input, int message)
    {
        int status = message & 0xFF;
        if (input == _listenInput)
        {
            switch (status)
            {
                case Rc5.Clock:
                    double now = _watch.Elapsed.TotalMilliseconds;
                    double gap = now - _lastTick;
                    _lastTick = now;
                    if (gap is > 0.5 and < 200) _tickAverage = _tickAverage <= 0 ? gap : _tickAverage * 0.95 + gap * 0.05;
                    Interlocked.Exchange(ref _lastClockSeen, Environment.TickCount64);
                    return;
                case Rc5.Start:
                    _rc5Playing = true;
                    return;
                case Rc5.Stop:
                    _rc5Playing = false;
                    return;
            }
            if ((status & 0xF0) == 0xC0 && Rc5.MemoryOf(message, Settings.FirstProgram) is { } memory)
            {
                _rc5Memory = memory;
                return;
            }
        }

        int type = status & 0xF0;
        if (type is not (0x80 or 0x90 or 0xB0 or 0xC0)) return;
        bool learning = _learning != null;
        if (!learning && _triggers.Count == 0) return;
        if (input == _listenInput && !learning) return; // the RC-5's own messages never press pads

        string key = Rc5.TriggerOf(input, message);
        bool press = Rc5.IsPress(message);
        if (!learning && !_triggers.Contains(key)) return;
        if (learning && !press) return;
        try { BeginInvoke(() => OnTrigger(key, press)); } catch (InvalidOperationException) { }
    }

    private void OnTrigger(string key, bool press)
    {
        if (_learning != null)
        {
            _learning.Trigger = key;
            SetStatus($"Learned: {TriggerText(key)} now presses \"{(_learning.Function == "" ? "CC " + _learning.Cc : _learning.Function)}\".", error: false);
            _learning = null;
            _save();
            RefreshPads();
            return;
        }
        for (int i = 0; i < Settings.Pads.Count; i++)
        {
            if (Settings.Pads[i].Trigger != key) continue;
            PressPad(i, press);
            if (press && key.Split('|')[1].StartsWith('C')) PressPad(i, down: false); // program change: no release message comes
        }
    }

    private void ShowFromRc5()
    {
        if (!_active) return;
        var parts = new List<string>();
        bool clockAlive = Environment.TickCount64 - Interlocked.Read(ref _lastClockSeen) < 1000 && _tickAverage > 0;
        if (clockAlive) parts.Add($"{Rc5.BpmFromTick(_tickAverage):0.0} BPM");
        if (_input != null) parts.Add(_rc5Playing ? "▶ playing" : "■ stopped");
        if (_rc5Memory > 0 && _rc5Memory != Settings.Memory)
        {
            Settings.Memory = _rc5Memory;
            _memory.Text = _rc5Memory.ToString("00");
            _save();
        }
        _fromRc5.Text = _input == null
            ? "Pick \"From RC-5\" to see its tempo, play state and memory here."
            : parts.Count > 0 ? "From the RC-5: " + string.Join("  ·  ", parts) : "From the RC-5: nothing received yet (turn on CLOCK OUT / PC OUT on the RC-5).";
    }

    private void SetStatus(string text, bool error)
    {
        _status.Text = text;
        _status.ForeColor = error ? Theme.Error : Theme.SubText;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _engine.ShortArrived -= OnShort;
            _clock.Dispose();
        }
        base.Dispose(disposing);
    }
}
