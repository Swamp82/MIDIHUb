using MidiHub.Core;
using MidiHub.Midi;

namespace MidiHub.UI;

/// <summary>
/// Remote control for a Behringer FLOW 8 mixer over its USB MIDI port.
/// The FLOW 8 only listens, so every control shows what Music Hub last sent ("—" = never sent).
/// This is the page of the FLOW 8 module; it holds the mixer's port open only while the module is on.
/// </summary>
internal sealed partial class Flow8Panel : UserControl, IModulePage
{
    private static readonly Color InputColor = Color.FromArgb(79, 140, 255);
    private static readonly Color MainColor = Color.FromArgb(240, 150, 60);
    private static readonly Color MonitorColor = Color.FromArgb(60, 190, 170);
    private static readonly Color FxColor = Color.FromArgb(170, 110, 240);
    private static readonly Color MuteColor = Color.FromArgb(200, 45, 50);
    private static readonly Color SoloColor = Color.FromArgb(225, 180, 40);
    private static readonly Color PhantomColor = Color.FromArgb(200, 45, 50);

    private readonly HubEngine _engine;
    private readonly Action _save;
    private readonly ComboBox _outputBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly Label _status = new() { AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
    private readonly Panel _content = new() { Dock = DockStyle.Fill, AutoScroll = true };
    private readonly List<(RadioButton Tab, Control Page)> _pages = new();
    private readonly Button _tapButton = new() { Text = "Tap tempo", Width = 150, Height = 44 };
    private readonly List<DateTime> _taps = new();
    private const string Title = "FLOW 8 mixer";
    private string? _output;
    private bool _filling;
    private bool _active;

    public Flow8Panel(HubEngine engine, Action save)
    {
        _engine = engine;
        _save = save;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(10, 8, 10, 0), WrapContents = false };
        top.Controls.Add(new Label { Text = "FLOW 8 USB MIDI port:", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
        top.Controls.Add(_outputBox);
        var sendAll = new Button { Text = "Send all to mixer…", AutoSize = true, Height = 27 };
        sendAll.Click += (_, _) => SendAll();
        top.Controls.Add(sendAll);
        top.Controls.Add(_status);

        var syncBar = BuildSyncBar();
        var tabs = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, Padding = new Padding(10, 4, 10, 0), WrapContents = false };
        var hint = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 40,
            Padding = new Padding(10, 2, 10, 2),
            ForeColor = SystemColors.GrayText,
            Text = "Over USB alone the FLOW 8 doesn't report its settings: the panel shows what Music Hub last sent (\"—\" = not sent yet). "
                 + "Turn on \"Follow the mixer\" to read them over Bluetooth. Drag, use the mouse wheel (Shift = faster) or the "
                 + "arrow keys; double-click resets a control.",
        };

        Controls.Add(_content);
        Controls.Add(hint);
        Controls.Add(tabs);
        Controls.Add(syncBar);
        Controls.Add(top);

        AddPage(tabs, "Channels", BuildChannels());
        AddPage(tabs, "Main && monitors", BuildBuses());
        AddPage(tabs, "Effects && snapshots", BuildEffects());
        _pages[0].Tab.Checked = true;

        Theme.Apply(this);
        Theme.StyleButton(sendAll);
        Theme.StyleButton(_syncNow);
        Theme.StyleButton(_tapButton, FxColor);
        foreach (var (tab, _) in _pages) StyleTab(tab);

        _outputBox.SelectedIndexChanged += (_, _) =>
        {
            if (_filling) return;
            SelectOutput((_outputBox.SelectedItem as PortItem)?.Name);
        };
    }

    /// <summary>
    /// The module was switched on (keep the mixer's port open and pick it) or off (let the port go).
    /// </summary>
    public void SetActive(bool active)
    {
        if (active == _active) return;
        _active = active;
        if (active)
        {
            _engine.HoldOutput(_output, true);
            DevicesChanged();
        }
        else
        {
            _engine.HoldOutput(_output, false);
        }
        UpdateSync();
    }

    /// <summary>True when a FLOW 8 port is connected (whether or not the module is on).</summary>
    public bool Flow8Connected => _engine.AvailableOutputs.Any(d => Flow8.IsFlow8(d.Name));

    /// <summary>Use this output from now on (e.g. chosen by right-clicking a board block).</summary>
    public void UseOutput(string output)
    {
        _engine.Config.Flow8Output = output;
        if (_active) DevicesChanged();
    }

    // ---- output port -----------------------------------------------------------------------

    private sealed record PortItem(string Name)
    {
        public override string ToString() => Name;
    }

    /// <summary>Call when MIDI devices were added or removed.</summary>
    public void DevicesChanged()
    {
        var names = _engine.AvailableOutputs.Select(d => d.Name).ToList();
        var wanted = _output != null && names.Contains(_output) ? _output
            : _engine.Config.Flow8Output != null && names.Contains(_engine.Config.Flow8Output) ? _engine.Config.Flow8Output
            : names.FirstOrDefault(Flow8.IsFlow8);

        _filling = true;
        _outputBox.Items.Clear();
        foreach (var n in names.OrderBy(n => Flow8.IsFlow8(n) ? 0 : 1)) _outputBox.Items.Add(new PortItem(n));
        _outputBox.SelectedItem = _outputBox.Items.Cast<PortItem>().FirstOrDefault(p => p.Name == wanted);
        _filling = false;

        SelectOutput(wanted);
        UpdateSync();
    }

    private void SelectOutput(string? name)
    {
        if (!_active) return;
        if (name != _output)
        {
            _engine.HoldOutput(_output, false);
            _output = name;
            _engine.HoldOutput(_output, true);
            if (name != null)
            {
                _engine.Config.Flow8Output = name;
                _save();
            }
        }

        UpdateTransport();
        if (_output == null)
            SetStatus(_bluetooth.Connected
                ? "No USB: connected by Bluetooth only (faders 1–6 can be moved; the rest is shown, not sent)."
                : "No USB connection to the FLOW 8. Connect it by USB, or turn on \"Follow the mixer\" to use Bluetooth.",
                error: !_bluetooth.Connected);
        else if (_engine.OutputStatus(_output) is { State: DeviceState.Error } bad)
            SetStatus($"Can't use {_output}: {bad.Error}", error: true);
        else
            SetStatus(Flow8.IsFlow8(_output) ? "Ready." : "Ready (this port's name doesn't look like a FLOW 8).", error: false);
    }

    private void SetStatus(string text, bool error)
    {
        _status.Text = text;
        _status.ForeColor = error ? Theme.Error : Theme.SubText;
    }

    /// <summary>Loads a mixer snapshot (also used by scenes). Returns null if sent, otherwise what went wrong.</summary>
    public string? LoadSnapshot(int number)
    {
        if (_output == null)
        {
            Send(Flow8.Snapshot(number)); // shows why in the panel's status line
            return "snapshots need the FLOW 8's USB cable";
        }
        var error = _engine.Send(_output, Flow8.Snapshot(number));
        if (error != null) SetStatus($"Could not send: {error}", error: true);
        else SetStatus($"Loaded snapshot {number}. The panel no longer matches the mixer until you move its controls.", error: false);
        return error;
    }

    private void Send(params int[] messages)
    {
        if (_output == null)
        {
            SetStatus(_bluetooth.Connected
                ? "Not sent: this needs the USB cable. Over Bluetooth only faders 1–6 can be moved so far."
                : "Not sent: connect the FLOW 8 by USB (or turn on \"Follow the mixer\" for Bluetooth).", error: true);
            return;
        }
        var error = _engine.Send(_output, messages);
        if (error != null) SetStatus($"Could not send: {error}", error: true);
        else if (_status.ForeColor == Theme.Error) SelectOutput(_output);
    }

    private void SendAll()
    {
        var stored = _engine.Config.Flow8;
        if (stored.Count == 0)
        {
            MessageBox.Show(this, "Nothing to send yet: no control on this panel has been set.", Title);
            return;
        }
        if (MessageBox.Show(this,
                $"Send all {stored.Count} values shown on this panel to the mixer?\n\nThis overwrites the mixer's current settings for those controls.",
                Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;

        var messages = new List<int>();
        foreach (var (key, value) in stored)
        {
            var parts = key.Split(':');
            if (parts[0] == "cc" && parts.Length == 3 && int.TryParse(parts[1], out var ch) && int.TryParse(parts[2], out var cc))
                messages.Add(Flow8.Cc(ch, cc, value));
            else if (parts[0] == "pc" && parts.Length == 2 && int.TryParse(parts[1], out var pch))
                messages.Add(Flow8.ProgramChange(pch, value));
        }
        Send(messages.ToArray());
        if (_status.ForeColor != Theme.Error) SetStatus($"Sent {messages.Count} values.", error: false);
    }

    // ---- building blocks ---------------------------------------------------------------------

    private void AddPage(FlowLayoutPanel tabs, string title, Control page)
    {
        var tab = new RadioButton { Text = title, Appearance = Appearance.Button, AutoSize = true, Margin = new Padding(0, 0, 6, 0) };
        page.Visible = false;
        _content.Controls.Add(page);
        tab.CheckedChanged += (_, _) =>
        {
            page.Visible = tab.Checked;
            StyleTab(tab);
        };
        tabs.Controls.Add(tab);
        _pages.Add((tab, page));
    }

    private static void StyleTab(RadioButton tab)
    {
        tab.FlatStyle = FlatStyle.Flat;
        tab.FlatAppearance.BorderColor = Theme.Border;
        tab.FlatAppearance.CheckedBackColor = Theme.Accent;
        tab.BackColor = tab.Checked ? Theme.Accent : Theme.Surface2;
        tab.ForeColor = tab.Checked ? Color.White : Theme.Text;
        tab.Padding = new Padding(10, 3, 10, 3);
        tab.Cursor = Cursors.Hand;
    }

    private static Panel Strip(string title, Color color, int width, int height)
    {
        var strip = new Panel { Width = width, Height = height, BackColor = Theme.Surface, Margin = new Padding(0, 0, 8, 0) };
        strip.Controls.Add(new Label
        {
            Text = title,
            Bounds = new Rectangle(0, 0, width, 26),
            TextAlign = ContentAlignment.MiddleCenter,
            BackColor = color,
            ForeColor = Theme.OnColor(color),
            Font = new Font(DefaultFont, FontStyle.Bold),
        });
        return strip;
    }

    private static void Caption(Control parent, string text, int x, int y, int width) =>
        parent.Controls.Add(new Label
        {
            Text = text.ToUpperInvariant(),
            Bounds = new Rectangle(x, y, width, 16),
            ForeColor = Theme.SubText,
            Font = new Font(DefaultFont.FontFamily, 7.5f, FontStyle.Bold),
        });

    /// <summary>A value control for one CC, saved under "cc:channel:number".</summary>
    private ParamBar Bar(Control parent, Rectangle bounds, string label, int channel, int cc, Func<int, string> format,
        int @default, Color color, bool bipolar = false, int max = 127, bool vertical = false, bool enabled = true)
    {
        var key = $"cc:{channel}:{cc}";
        var bar = new ParamBar
        {
            Bounds = bounds,
            Label = label,
            Maximum = max,
            Default = @default,
            Bipolar = bipolar,
            Vertical = vertical,
            Format = format,
            BarColor = color,
            Enabled = enabled,
        };
        if (enabled && _engine.Config.Flow8.TryGetValue(key, out var stored)) bar.SetValue(stored, known: true);
        else bar.SetValue(@default, known: false);
        bar.Changed += b =>
        {
            _engine.Config.Flow8[key] = b.Value;
            SendControl(key, b.Value, Flow8.Cc(channel, cc, b.Value));
            UserChanged(key, b.Value);
            _save();
        };
        if (enabled)
        {
            _setters[key] = v => bar.SetValue(v, known: true);
            _controls[key] = bar;
        }
        parent.Controls.Add(bar);
        return bar;
    }

    /// <summary>An on/off button for one CC (0 = off, 127 = on), saved like <see cref="Bar"/>.</summary>
    private CheckBox Toggle(Control parent, Rectangle bounds, string text, int channel, int cc, Color onColor, bool enabled = true)
    {
        var key = $"cc:{channel}:{cc}";
        var box = new CheckBox
        {
            Text = text,
            Bounds = bounds,
            Appearance = Appearance.Button,
            TextAlign = ContentAlignment.MiddleCenter,
            FlatStyle = FlatStyle.Flat,
            Enabled = enabled,
            Cursor = Cursors.Hand,
            Font = new Font(DefaultFont, FontStyle.Bold),
        };
        box.FlatAppearance.BorderColor = Theme.Border;
        box.FlatAppearance.CheckedBackColor = onColor;
        bool known = enabled && _engine.Config.Flow8.TryGetValue(key, out var stored);
        box.Checked = known && _engine.Config.Flow8[key] > 0;
        void Paint()
        {
            box.BackColor = box.Checked ? onColor : Theme.Surface2;
            box.ForeColor = !box.Enabled ? Theme.Offline : box.Checked ? Theme.OnColor(onColor) : known ? Theme.Text : Theme.SubText;
        }
        Paint();
        box.CheckedChanged += (_, _) =>
        {
            known = true;
            Paint();
            if (_applyingFromMixer) return;
            int value = box.Checked ? 127 : 0;
            _engine.Config.Flow8[key] = value;
            Send(Flow8.Cc(channel, cc, value));
            UserChanged(key, value);
            _save();
        };
        if (enabled)
        {
            _setters[key] = v =>
            {
                known = true;
                box.Checked = v > 0;
                Paint();
            };
            _controls[key] = box;
        }
        parent.Controls.Add(box);
        return box;
    }

    private static FlowLayoutPanel Row() => new()
    {
        Location = new Point(10, 10),
        AutoSize = true,
        WrapContents = false,
        BackColor = Theme.Background,
    };

    // ---- pages -------------------------------------------------------------------------------

    private Control BuildChannels()
    {
        var row = Row();
        const int w = 150, x = 8, bw = w - 16, h = 22, gap = 25;
        for (int input = 0; input < Flow8.InputCount; input++)
        {
            int ch = input;
            bool usb = input == Flow8.UsbBtInput;
            var strip = Strip(Flow8.InputNames[input], InputColor, w, 690);
            int y = 34;

            Bar(strip, new Rectangle(x, y, bw, h), "Gain", ch, (int)Flow8InputParam.Gain, Flow8.GainText, 0, InputColor,
                enabled: Flow8.Supports(input, Flow8InputParam.Gain));
            y += gap;
            Bar(strip, new Rectangle(x, y, bw, h), "Low cut", ch, (int)Flow8InputParam.LowCut, Flow8.LowCutText, 0, InputColor,
                enabled: !usb);
            y += gap;
            Bar(strip, new Rectangle(x, y, bw, h), "Comp", ch, (int)Flow8InputParam.Compressor, Flow8.PercentText, 0, InputColor,
                max: 100, enabled: !usb);
            y += gap;
            Toggle(strip, new Rectangle(x, y, bw, h + 2), "48V phantom", ch, (int)Flow8InputParam.Phantom, PhantomColor,
                enabled: Flow8.Supports(input, Flow8InputParam.Phantom));
            y += gap + 8;

            Caption(strip, "EQ", x, y, bw);
            y += 17;
            foreach (var (label, param) in new[]
                     {
                         ("High", Flow8InputParam.EqHigh), ("Hi mid", Flow8InputParam.EqHiMid),
                         ("Lo mid", Flow8InputParam.EqLowMid), ("Low", Flow8InputParam.EqLow),
                     })
            {
                Bar(strip, new Rectangle(x, y, bw, h), label, ch, (int)param, Flow8.EqText, 64, InputColor, bipolar: true);
                y += gap;
            }
            y += 4;
            Bar(strip, new Rectangle(x, y, bw, h), Flow8.IsStereo(input) ? "Balance" : "Pan", ch, (int)Flow8InputParam.Pan,
                Flow8.PanText, 64, InputColor, bipolar: true);
            y += gap + 8;

            Caption(strip, "Sends", x, y, bw);
            y += 17;
            Bar(strip, new Rectangle(x, y, bw, h), "Mon 1", ch, (int)Flow8InputParam.SendMon1, Flow8.LevelText, 0, MonitorColor);
            y += gap;
            Bar(strip, new Rectangle(x, y, bw, h), "Mon 2", ch, (int)Flow8InputParam.SendMon2, Flow8.LevelText, 0, MonitorColor);
            y += gap;
            Bar(strip, new Rectangle(x, y, bw, h), "FX 1", ch, (int)Flow8InputParam.SendFx1, Flow8.LevelText, 0, FxColor);
            y += gap;
            Bar(strip, new Rectangle(x, y, bw, h), "FX 2", ch, (int)Flow8InputParam.SendFx2, Flow8.LevelText, 0, FxColor);
            y += gap + 8;

            Toggle(strip, new Rectangle(x, y, bw / 2 - 2, 28), "MUTE", ch, (int)Flow8InputParam.Mute, MuteColor);
            Toggle(strip, new Rectangle(x + bw / 2 + 2, y, bw / 2 - 2, 28), "SOLO", ch, (int)Flow8InputParam.Solo, SoloColor);
            y += 36;

            Bar(strip, new Rectangle((w - 48) / 2, y, 48, strip.Height - y - 8), "Level", ch, (int)Flow8InputParam.Level,
                Flow8.LevelText, Flow8.UnityLevel, InputColor, vertical: true);

            row.Controls.Add(strip);
        }
        return row;
    }

    private Control BuildBuses()
    {
        var row = Row();
        foreach (var bus in new[] { Flow8Bus.Main, Flow8Bus.Mon1, Flow8Bus.Mon2, Flow8Bus.Fx1, Flow8Bus.Fx2 })
        {
            int ch = Flow8.BusChannel(bus);
            var color = bus == Flow8Bus.Main ? MainColor : bus is Flow8Bus.Mon1 or Flow8Bus.Mon2 ? MonitorColor : FxColor;
            string title = bus switch
            {
                Flow8Bus.Main => "Main",
                Flow8Bus.Mon1 => "Monitor 1",
                Flow8Bus.Mon2 => "Monitor 2",
                Flow8Bus.Fx1 => "FX 1 return",
                _ => "FX 2 return",
            };

            if (!Flow8.HasLimiterAndEq(bus))
            {
                var narrow = Strip(title, color, 110, 400);
                Bar(narrow, new Rectangle(31, 40, 48, 350), "Level", ch, 7, Flow8.LevelText, Flow8.UnityLevel, color, vertical: true);
                row.Controls.Add(narrow);
                continue;
            }

            var strip = Strip(title, color, 370, 400);
            int y = 34;
            Bar(strip, new Rectangle(8, y, 290, 22), "Limiter", ch, 8, Flow8.LimiterText, 127, color);
            y += 25;
            if (Flow8.HasBalance(bus))
                Bar(strip, new Rectangle(8, y, 290, 22), "Balance", ch, 10, Flow8.PanText, 64, color, bipolar: true);
            y += 33;
            Caption(strip, "9-band EQ (Hz)", 8, y, 290);
            y += 18;
            for (int band = 0; band < 9; band++)
                Bar(strip, new Rectangle(8 + band * 32, y, 28, 390 - y), Flow8.EqBands[band], ch, 11 + band,
                    v => Flow8.EqText(v).Replace(" dB", ""), 64, color, bipolar: true, vertical: true);
            Bar(strip, new Rectangle(310, 34, 52, 356), "Level", ch, 7, Flow8.LevelText, Flow8.UnityLevel, color, vertical: true);
            row.Controls.Add(strip);
        }
        return row;
    }

    private Control BuildEffects()
    {
        var row = Row();
        for (int slot = 0; slot < 2; slot++)
        {
            int s = slot, ch = Flow8.Fx1SlotChannel + slot;
            var strip = Strip($"FX {slot + 1}", FxColor, 260, 230);
            Caption(strip, "Preset", 10, 36, 240);
            var preset = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Bounds = new Rectangle(10, 54, 240, 24) };
            preset.Items.Add("— (not sent)");
            for (int p = 1; p <= 16; p++) preset.Items.Add($"Preset {p}");
            var key = $"pc:{ch}";
            preset.SelectedIndex = _engine.Config.Flow8.TryGetValue(key, out var stored) && stored is >= 1 and <= 16 ? stored : 0;
            preset.SelectedIndexChanged += (_, _) =>
            {
                if (preset.SelectedIndex < 1 || _applyingFromMixer) return;
                _engine.Config.Flow8[key] = preset.SelectedIndex;
                Send(Flow8.FxPreset(s, preset.SelectedIndex));
                UserChanged(key, preset.SelectedIndex);
                _save();
            };
            _setters[key] = v => { if (v is >= 1 and <= 16) preset.SelectedIndex = v; };
            _controls[key] = preset;
            strip.Controls.Add(preset);

            Caption(strip, "Parameters", 10, 94, 240);
            Bar(strip, new Rectangle(10, 112, 240, 24), "Parameter 1", ch, 1, Flow8.PercentText, 50, FxColor, max: 100);
            Toggle(strip, new Rectangle(10, 144, 240, 28), "Parameter 2: value B (off = A)", ch, 2, FxColor);
            strip.Controls.Add(new Label
            {
                Text = slot == 0 ? "What each parameter does depends on the preset." : "Tap tempo works with presets 1–12 (delays).",
                Bounds = new Rectangle(10, 182, 240, 40),
                ForeColor = Theme.SubText,
            });
            row.Controls.Add(strip);
        }

        var global = Strip("Global", MainColor, 420, 230);
        Toggle(global, new Rectangle(10, 40, 190, 44), "MUTE ALL FX", Flow8.GlobalChannel, 1, MuteColor);
        _tapButton.Location = new Point(210, 40);
        _tapButton.Size = new Size(200, 44);
        _tapButton.Click += (_, _) => Tap();
        global.Controls.Add(_tapButton);

        Caption(global, "Load snapshot", 10, 98, 400);
        for (int n = 1; n <= 15; n++)
        {
            int number = n;
            var b = new Button { Text = n.ToString(), Bounds = new Rectangle(10 + (n - 1) % 8 * 50, 116 + (n - 1) / 8 * 34, 46, 30) };
            Theme.StyleButton(b);
            b.Padding = Padding.Empty;
            b.Click += (_, _) =>
            {
                Send(Flow8.Snapshot(number));
                if (_status.ForeColor != Theme.Error)
                    SetStatus($"Loaded snapshot {number}. The panel no longer matches the mixer until you move its controls.", error: false);
            };
            global.Controls.Add(b);
        }
        var reset = new Button { Text = "Reset mixer…", Bounds = new Rectangle(310, 150, 100, 30) };
        Theme.StyleButton(reset, Theme.Danger);
        reset.Padding = Padding.Empty;
        reset.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Reset the whole FLOW 8 to its default settings?\n\nEverything not saved in a snapshot on the mixer is lost.",
                    Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            Send(Flow8.ResetMixer());
            if (_status.ForeColor != Theme.Error) SetStatus("Mixer reset. The panel no longer matches the mixer.", error: false);
        };
        global.Controls.Add(reset);
        row.Controls.Add(global);
        return row;
    }

    private void Tap()
    {
        Send(Flow8.TapTempo());
        var now = DateTime.Now;
        if (_taps.Count > 0 && (now - _taps[^1]).TotalSeconds > 2) _taps.Clear();
        _taps.Add(now);
        if (_taps.Count > 4) _taps.RemoveAt(0);
        if (_taps.Count >= 2)
        {
            double seconds = (_taps[^1] - _taps[0]).TotalSeconds / (_taps.Count - 1);
            _tapButton.Text = $"Tap tempo  ({60 / seconds:0} BPM)";
        }
    }
}
