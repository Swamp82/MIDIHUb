using System.Diagnostics;
using MidiHub.Core;
using MidiHub.Midi;

namespace MidiHub.UI;

/// <summary>
/// The MIDI clock module: one tempo for every device. Music Hub sends the clock (with tap tempo), or follows
/// another device's clock and passes it on; start/stop go to every ticked device at once.
/// </summary>
internal sealed class ClockPanel : UserControl, IModulePage
{
    private const string Internal = "Music Hub (its own clock)";

    private readonly HubEngine _engine;
    private readonly Action _save;
    private readonly MidiClock _clock = new();
    private readonly ComboBox _source = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly Label _status = new() { AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
    private readonly Label _bpmText = new() { AutoSize = false, Size = new Size(260, 90), TextAlign = ContentAlignment.MiddleCenter };
    private readonly NumericUpDown _bpm = new() { Minimum = Rc5.MinBpm, Maximum = Rc5.MaxBpm, DecimalPlaces = 1, Width = 80 };
    private readonly Button _tap = new() { Text = "TAP", Size = new Size(150, 90) };
    private readonly Panel[] _beats = Enumerable.Range(0, 4).Select(_ => new Panel { Size = new Size(46, 22), Margin = new Padding(0, 0, 8, 0) }).ToArray();
    private readonly CheckedListBox _outputs = new() { CheckOnClick = true, Width = 360, Height = 200, BorderStyle = BorderStyle.None };
    private readonly Label _playing = new() { AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
    private readonly List<double> _taps = new();
    private readonly Stopwatch _watch = Stopwatch.StartNew();

    private bool _active;
    private bool _filling;
    private volatile Action<int>[] _senders = Array.Empty<Action<int>>();
    private volatile string? _following;
    private volatile string? _learning; // "tap", "start", "stop"
    private volatile bool _hasTriggers;
    private readonly HashSet<string> _heldOutputs = new();
    private string? _heldInput;

    // Followed clock (driver thread)
    private double _lastTick, _tickAverage;
    private long _externalTicks, _lastTickSeen;

    private ClockSettings Settings => _engine.Config.Clock;

    public ClockPanel(HubEngine engine, Action save)
    {
        _engine = engine;
        _save = save;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(10, 8, 10, 0), WrapContents = false };
        top.Controls.Add(new Label { Text = "Clock from:", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
        top.Controls.Add(_source);
        var learn = new Button { Text = "Footswitch…", AutoSize = true };
        learn.Click += (_, _) => ShowLearnMenu(learn);
        top.Controls.Add(learn);
        top.Controls.Add(_status);

        var main = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(10), FlowDirection = FlowDirection.TopDown, WrapContents = false };

        var tempoRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 10) };
        var minus = new Button { Text = "−", Size = new Size(60, 90) };
        minus.Click += (_, _) => SetBpm(Settings.Bpm - 1);
        var plus = new Button { Text = "+", Size = new Size(60, 90) };
        plus.Click += (_, _) => SetBpm(Settings.Bpm + 1);
        _bpmText.Font = new Font(Font.FontFamily, 40f, FontStyle.Bold);
        _bpmText.Cursor = Cursors.Hand;
        _bpmText.Click += (_, _) => { _bpm.Focus(); _bpm.Select(0, 10); };
        _tap.Click += (_, _) => Tap();
        tempoRow.Controls.AddRange(new Control[] { minus, _bpmText, plus, _tap });
        main.Controls.Add(tempoRow);

        var exact = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 10) };
        exact.Controls.Add(new Label { Text = "BPM:", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
        exact.Controls.Add(_bpm);
        exact.Controls.Add(new Label { Text = "   Beat:", AutoSize = true, Padding = new Padding(0, 6, 6, 0) });
        exact.Controls.AddRange(_beats);
        main.Controls.Add(exact);

        var transport = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 14) };
        var start = new Button { Text = "▶  START all", Size = new Size(200, 64) };
        start.Click += (_, _) => StartAll();
        var stop = new Button { Text = "■  STOP all", Size = new Size(200, 64) };
        stop.Click += (_, _) => StopAll();
        transport.Controls.AddRange(new Control[] { start, stop, _playing });
        main.Controls.Add(transport);

        main.Controls.Add(new Label { Text = "SEND THE CLOCK AND START/STOP TO", AutoSize = true, ForeColor = Theme.SubText, Font = new Font(Font.FontFamily, 7.5f, FontStyle.Bold) });
        main.Controls.Add(_outputs);

        var hint = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 40,
            Padding = new Padding(10, 2, 10, 2),
            ForeColor = SystemColors.GrayText,
            Text = "Set each ticked device to follow external MIDI clock (on the RC-5: SYNC CLOCK = AUTO). "
                 + "Don't also wire one device's clock to the same device on the board, or it gets the clock twice.",
        };

        Controls.Add(main);
        Controls.Add(hint);
        Controls.Add(top);
        Theme.Apply(this);
        Theme.StyleButton(start, Color.FromArgb(46, 140, 80));
        Theme.StyleButton(stop, Theme.Danger);
        Theme.StyleButton(_tap, Color.FromArgb(120, 80, 200));
        foreach (var b in new[] { start, stop, _tap, minus, plus }) b.Font = new Font(Font.FontFamily, 14f, FontStyle.Bold);
        _outputs.BackColor = Theme.Surface;

        _filling = true;
        _bpm.Value = (decimal)Settings.Bpm;
        _filling = false;
        _clock.Bpm = Settings.Bpm;
        ShowBpm(Settings.Bpm);

        _bpm.ValueChanged += (_, _) => { if (!_filling) SetBpm((double)_bpm.Value); };
        _source.SelectedIndexChanged += (_, _) =>
        {
            if (_filling) return;
            Settings.Source = _source.SelectedItem as string is { } s && s != Internal ? s : null;
            _save();
            Connect();
        };
        _outputs.ItemCheck += (_, e) =>
        {
            if (_filling) return;
            var name = (string)_outputs.Items[e.Index];
            BeginInvoke(() =>
            {
                Settings.Outputs.Remove(name);
                if (_outputs.GetItemChecked(_outputs.Items.IndexOf(name))) Settings.Outputs.Add(name);
                _save();
                Connect();
            });
        };

        var timer = new System.Windows.Forms.Timer { Interval = 40 };
        timer.Tick += (_, _) => { if (_active) ShowBeat(); };
        timer.Start();
        Disposed += (_, _) => timer.Dispose();
        UpdateTriggers();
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
            foreach (var o in _heldOutputs) _engine.HoldOutput(o, false);
            _heldOutputs.Clear();
            _engine.HoldInput(_heldInput, false);
            _heldInput = null;
            _senders = Array.Empty<Action<int>>();
            _following = null;
        }
    }

    public void DevicesChanged()
    {
        if (!_active) return;
        var outs = _engine.AvailableOutputs.Select(d => d.Name).ToList();
        var ins = _engine.AvailableInputs.Select(d => d.Name).ToList();
        _filling = true;
        _source.Items.Clear();
        _source.Items.Add(Internal);
        foreach (var i in ins) _source.Items.Add(i);
        if (Settings.Source != null && !ins.Contains(Settings.Source)) _source.Items.Add(Settings.Source);
        _source.SelectedItem = Settings.Source ?? Internal;

        _outputs.Items.Clear();
        foreach (var o in outs.Concat(Settings.Outputs.Where(o => !outs.Contains(o))))
            _outputs.Items.Add(o, Settings.Outputs.Contains(o));
        _filling = false;
        Connect();
    }

    /// <summary>Opens the chosen ports and (re)starts the internal clock or the passing-on of the followed clock.</summary>
    private void Connect()
    {
        if (!_active) return;
        var available = _engine.AvailableOutputs.Select(d => d.Name).ToHashSet();
        var wanted = Settings.Outputs.Where(available.Contains).ToHashSet();
        foreach (var o in _heldOutputs.Except(wanted).ToList()) { _engine.HoldOutput(o, false); _heldOutputs.Remove(o); }
        foreach (var o in wanted.Except(_heldOutputs).ToList()) { _engine.HoldOutput(o, true); _heldOutputs.Add(o); }

        if (_heldInput != Settings.Source)
        {
            _engine.HoldInput(_heldInput, false);
            _heldInput = Settings.Source;
            _engine.HoldInput(_heldInput, true);
            _tickAverage = 0;
        }

        _senders = wanted.Select(o => _engine.DirectSender(o)).OfType<Action<int>>().ToArray();
        _following = Settings.Source;
        if (Settings.Source == null && _senders.Length > 0)
        {
            _clock.Start(() => SendAll);
        }
        else _clock.Stop();

        int missing = Settings.Outputs.Count - _senders.Length;
        if (Settings.Outputs.Count == 0) SetStatus("Tick the devices that should get the clock.", error: false);
        else if (Settings.Source != null && !_engine.AvailableInputs.Any(d => d.Name == Settings.Source))
            SetStatus($"{Settings.Source} isn't connected.", error: true);
        else if (missing > 0) SetStatus($"{missing} ticked device(s) aren't connected or can't be opened.", error: true);
        else SetStatus(Settings.Source == null ? $"Sending the clock to {_senders.Length} device(s)." : $"Passing on the clock from {Settings.Source}.", error: false);
    }

    private void SendAll(int message)
    {
        foreach (var send in _senders) send(message);
    }

    // ---- tempo and transport -------------------------------------------------------------------

    /// <summary>Sets the tempo (also used by scenes).</summary>
    public void SetBpm(double bpm)
    {
        bpm = Math.Round(Math.Clamp(bpm, Rc5.MinBpm, Rc5.MaxBpm), 1);
        Settings.Bpm = bpm;
        _clock.Bpm = bpm;
        _filling = true;
        _bpm.Value = (decimal)bpm;
        _filling = false;
        ShowBpm(bpm);
        _save();
    }

    private void Tap()
    {
        double now = _watch.Elapsed.TotalSeconds;
        if (_taps.Count > 0 && now - _taps[^1] > 2) _taps.Clear();
        _taps.Add(now);
        if (_taps.Count > 6) _taps.RemoveAt(0);
        if (Rc5.BpmFromTaps(_taps) is { } bpm) SetBpm(bpm);
    }

    private void StartAll()
    {
        if (_senders.Length == 0) { SetStatus("Not started: tick at least one connected device.", error: true); return; }
        _clock.ResetTicks();
        Interlocked.Exchange(ref _externalTicks, 0);
        SendAll(Rc5.Start);
        _playing.Text = "   ▶ playing";
    }

    private void StopAll()
    {
        SendAll(Rc5.Stop);
        _playing.Text = "   ■ stopped";
    }

    private void ShowBpm(double bpm) => _bpmText.Text = bpm.ToString(bpm % 1 == 0 ? "0" : "0.0");

    private void ShowBeat()
    {
        long ticks;
        if (_following != null)
        {
            bool alive = Environment.TickCount64 - Interlocked.Read(ref _lastTickSeen) < 1000 && _tickAverage > 0;
            if (alive)
            {
                double bpm = Math.Round(Rc5.BpmFromTick(_tickAverage), 1);
                ShowBpm(bpm);
            }
            else _bpmText.Text = "—";
            ticks = alive ? Interlocked.Read(ref _externalTicks) : -1;
        }
        else ticks = _clock.Running ? _clock.Ticks : -1;

        int beat = ticks < 0 ? -1 : (int)(ticks / 24 % 4);
        bool flash = ticks >= 0 && ticks % 24 < 6;
        for (int i = 0; i < 4; i++)
            _beats[i].BackColor = i == beat ? (flash ? (i == 0 ? Theme.Accent : Theme.Online) : Theme.Mix(Theme.Online, Theme.Surface, 0.6f)) : Theme.Surface2;
    }

    // ---- MIDI in (driver thread) --------------------------------------------------------------

    private void OnShort(string input, int message)
    {
        int status = message & 0xFF;
        if (input == _following && status is Rc5.Clock or Rc5.Start or Rc5.Stop or 0xFB)
        {
            foreach (var send in _senders) send(status);
            if (status == Rc5.Clock)
            {
                double now = _watch.Elapsed.TotalMilliseconds, gap = now - _lastTick;
                _lastTick = now;
                if (gap is > 0.5 and < 200) _tickAverage = _tickAverage <= 0 ? gap : _tickAverage * 0.95 + gap * 0.05;
                Interlocked.Increment(ref _externalTicks);
                Interlocked.Exchange(ref _lastTickSeen, Environment.TickCount64);
            }
            else if (status == Rc5.Start) Interlocked.Exchange(ref _externalTicks, 0);
            return;
        }
        if (!_hasTriggers && _learning == null) return;
        if ((status & 0xF0) is not (0x90 or 0xB0 or 0xC0) || !Rc5.IsPress(message)) return;
        string key = Rc5.TriggerOf(input, message);
        try { BeginInvoke(() => OnTrigger(key)); } catch (InvalidOperationException) { }
    }

    private void OnTrigger(string key)
    {
        if (_learning is { } what)
        {
            _learning = null;
            if (Settings.TapTrigger == key) Settings.TapTrigger = null;
            if (Settings.StartTrigger == key) Settings.StartTrigger = null;
            if (Settings.StopTrigger == key) Settings.StopTrigger = null;
            switch (what)
            {
                case "tap": Settings.TapTrigger = key; break;
                case "start": Settings.StartTrigger = key; break;
                case "stop": Settings.StopTrigger = key; break;
            }
            _save();
            UpdateTriggers();
            SetStatus("Learned.", error: false);
            return;
        }
        if (key == Settings.TapTrigger) Tap();
        else if (key == Settings.StartTrigger) StartAll();
        else if (key == Settings.StopTrigger) StopAll();
    }

    private void UpdateTriggers() =>
        _hasTriggers = Settings.TapTrigger != null || Settings.StartTrigger != null || Settings.StopTrigger != null;

    private void ShowLearnMenu(Control at)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripLabel("Use a footswitch, pad or key for") { Font = new Font(Font, FontStyle.Bold) });
        AddLearn(menu, "tap", "Tap tempo", Settings.TapTrigger, () => Settings.TapTrigger = null);
        AddLearn(menu, "start", "Start all", Settings.StartTrigger, () => Settings.StartTrigger = null);
        AddLearn(menu, "stop", "Stop all", Settings.StopTrigger, () => Settings.StopTrigger = null);
        menu.Show(at, new Point(0, at.Height));
    }

    private void AddLearn(ContextMenuStrip menu, string id, string label, string? trigger, Action forget)
    {
        menu.Items.Add(trigger == null ? $"{label}: learn…" : $"{label}: set (learn again…)", null, (_, _) =>
        {
            _learning = id;
            SetStatus($"Press the footswitch, pad or key for \"{label}\"…", error: false);
        });
        if (trigger != null) menu.Items.Add($"{label}: forget", null, (_, _) => { forget(); _save(); UpdateTriggers(); });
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
