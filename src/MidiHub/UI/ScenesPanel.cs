using MidiHub.Core;
using MidiHub.Midi;

namespace MidiHub.UI;

/// <summary>
/// The Live scenes module: big buttons that each call up a saved setup (wires, FLOW 8 snapshot, RC-5 memory).
/// A scene can also be called up from a learned key, pad, footswitch or program change, and two more
/// learned controls step to the next / previous scene. Wires that are the same in both scenes keep playing;
/// the others release their notes, so nothing hangs.
/// </summary>
internal sealed class ScenesPanel : UserControl, IModulePage
{
    private static readonly Color SceneColor = Color.FromArgb(46, 52, 66);

    private readonly HubEngine _engine;
    private readonly Action _routesChanged;
    private readonly Func<int, string?> _loadFlow8Snapshot;
    private readonly Func<int, string?> _selectRc5Memory;
    private readonly Func<double, string?> _setTempo;
    private readonly FlowLayoutPanel _grid = new() { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(10), BackColor = Theme.Background };
    private readonly Label _now = new() { AutoSize = true, Font = new Font(Control.DefaultFont.FontFamily, 14f, FontStyle.Bold), Padding = new Padding(0, 4, 12, 0) };
    private readonly Label _changed = new() { AutoSize = true, Padding = new Padding(0, 9, 6, 0), ForeColor = Color.FromArgb(240, 180, 70), Visible = false };
    private readonly Button _update = new() { Text = "Update scene with the current wires", AutoSize = true, Visible = false };
    private readonly Label _status = new() { AutoSize = true, Padding = new Padding(0, 9, 0, 0) };
    private readonly Label _empty = new()
    {
        AutoSize = false,
        Size = new Size(640, 90),
        ForeColor = Theme.SubText,
        Text = "No scenes yet.\nSet up your wires on the MIDI routing board, then click \"＋ Save current setup as a scene\".\n"
             + "Make another setup and save it too; then switch between them here with one click.",
    };

    private bool _active;
    private volatile string? _learning; // "next", "previous" or a scene id
    private volatile bool _hasTriggers;

    private SceneSettings Settings => _engine.Config.Scenes;

    public ScenesPanel(HubEngine engine, Action routesChanged, Func<int, string?> loadFlow8Snapshot, Func<int, string?> selectRc5Memory, Func<double, string?> setTempo)
    {
        _setTempo = setTempo;
        _engine = engine;
        _routesChanged = routesChanged;
        _loadFlow8Snapshot = loadFlow8Snapshot;
        _selectRc5Memory = selectRc5Memory;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 48, Padding = new Padding(10, 8, 10, 0), WrapContents = false };
        var add = new Button { Text = "＋  Save current setup as a scene", AutoSize = true };
        add.Click += (_, _) => AddScene();
        var prev = new Button { Text = "◀  Previous", AutoSize = true };
        prev.Click += (_, _) => Step(-1);
        var next = new Button { Text = "Next  ▶", AutoSize = true };
        next.Click += (_, _) => Step(+1);
        var learn = new Button { Text = "Footswitch…", AutoSize = true };
        learn.Click += (_, _) => ShowStepMenu(learn);
        bar.Controls.AddRange(new Control[] { add, prev, next, learn, _status });

        var nowBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(10, 4, 10, 0), WrapContents = false };
        _update.Click += (_, _) =>
        {
            if (Current is not { } scene) return;
            Scenes.Update(scene, _engine.Config.Routes);
            Save();
            SetStatus($"\"{scene.Name}\" now holds the current wires.", error: false);
        };
        nowBar.Controls.AddRange(new Control[] { _now, _changed, _update });

        var hint = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 40,
            Padding = new Padding(10, 2, 10, 2),
            ForeColor = SystemColors.GrayText,
            Text = "Click a scene to call it up (or press 1–9, ← →). Right-click a scene to rename it, update it, add a FLOW 8 snapshot "
                 + "or RC-5 memory, or call it up from a key, pad, footswitch or program change.",
        };

        Controls.Add(_grid);
        Controls.Add(hint);
        Controls.Add(nowBar);
        Controls.Add(bar);
        Theme.Apply(this);
        Theme.StyleButton(add, Theme.Accent);
        Theme.StyleButton(_update, Color.FromArgb(150, 105, 30));

        var timer = new System.Windows.Forms.Timer { Interval = 500 };
        timer.Tick += (_, _) => { if (_active) ShowChanged(); };
        timer.Start();
        Disposed += (_, _) => timer.Dispose();

        Rebuild();
    }

    private Scene? Current => Settings.List.FirstOrDefault(s => s.Id == Settings.Current);

    private void Save() => _routesChanged();

    // ---- module lifecycle --------------------------------------------------------------------

    public void SetActive(bool active)
    {
        if (active == _active) return;
        _active = active;
        if (active)
        {
            _engine.ShortArrived += OnShort;
            Rebuild();
        }
        else
        {
            _engine.ShortArrived -= OnShort;
            _learning = null;
        }
    }

    public void DevicesChanged() { }

    // ---- scene buttons -----------------------------------------------------------------------

    private void Rebuild()
    {
        _grid.SuspendLayout();
        foreach (Control c in _grid.Controls.Cast<Control>().ToList())
        {
            _grid.Controls.Remove(c);
            if (c != _empty) c.Dispose();
        }
        if (Settings.List.Count == 0) _grid.Controls.Add(_empty);
        for (int i = 0; i < Settings.List.Count; i++)
        {
            var scene = Settings.List[i];
            bool live = scene.Id == Settings.Current;
            var b = new Button
            {
                Size = new Size(230, 116),
                Margin = new Padding(0, 0, 10, 10),
                TextAlign = ContentAlignment.MiddleCenter,
                Text = ButtonText(i, scene),
                Tag = scene,
            };
            Theme.StyleButton(b, live ? Theme.Accent : SceneColor);
            b.Font = new Font(Font.FontFamily, 11f, FontStyle.Bold);
            b.MouseUp += (_, e) =>
            {
                if (e.Button == MouseButtons.Left) CallUp(scene);
                else if (e.Button == MouseButtons.Right) ShowSceneMenu(scene, b);
            };
            _grid.Controls.Add(b);
        }
        _grid.ResumeLayout();
        _hasTriggers = Settings.List.Any(s => s.Trigger != null) || Settings.NextTrigger != null || Settings.PreviousTrigger != null;
        ShowChanged();
    }

    private static string ButtonText(int index, Scene scene)
    {
        var lines = new List<string> { (index < 9 ? $"{index + 1}.  " : "") + scene.Name };
        var extras = new List<string> { scene.Routes.Count == 1 ? "1 wire" : $"{scene.Routes.Count} wires" };
        if (scene.Flow8Snapshot is { } snap) extras.Add($"FLOW 8 snap {snap}");
        if (scene.Rc5Memory is { } memory) extras.Add($"RC-5 mem {memory}");
        if (scene.Bpm is { } bpm) extras.Add($"{bpm:0.#} BPM");
        lines.Add(string.Join(" · ", extras));
        if (scene.Trigger != null) lines.Add("⚡ " + TriggerText(scene.Trigger));
        return string.Join("\n", lines);
    }

    private void ShowChanged()
    {
        var current = Current;
        _now.Text = current == null ? "No scene called up" : "Now: " + current.Name;
        bool changed = current != null && !Scenes.Matches(current, _engine.Config.Routes);
        if (_changed.Visible != changed)
        {
            _changed.Visible = changed;
            _update.Visible = changed;
        }
        _changed.Text = "wires changed since it was saved";
    }

    // ---- actions -----------------------------------------------------------------------------

    /// <summary>Calls up a scene: its wires, then its FLOW 8 snapshot and RC-5 memory.</summary>
    private void CallUp(Scene scene)
    {
        var config = _engine.Config;
        config.Routes = Scenes.RoutesFor(scene, config.Routes);
        Settings.Current = scene.Id;
        Save(); // applies the wires (the router releases notes of wires that changed) and refreshes the board

        var done = new List<string> { $"\"{scene.Name}\" is live" };
        var problems = new List<string>();
        if (scene.Flow8Snapshot is { } snap)
        {
            if (_loadFlow8Snapshot(snap) is { } error) problems.Add($"FLOW 8 snapshot {snap} not loaded: {error}");
            else done.Add($"FLOW 8 snapshot {snap}");
        }
        if (scene.Bpm is { } bpm)
        {
            if (_setTempo(bpm) is { } error) problems.Add($"tempo {bpm:0.#} set, but {error}");
            else done.Add($"{bpm:0.#} BPM");
        }
        if (scene.Rc5Memory is { } memory)
        {
            if (_selectRc5Memory(memory) is { } error) problems.Add($"RC-5 memory {memory} not selected: {error}");
            else done.Add($"RC-5 memory {memory}");
        }
        if (!_engine.RoutingEnabled) problems.Add("the MIDI routing module is off, so the wires don't play");
        SetStatus(string.Join(" · ", done) + (problems.Count > 0 ? ". " + string.Join("; ", problems) : ""), problems.Count > 0);
        Rebuild();
    }

    private void Step(int direction)
    {
        if (Scenes.Step(Settings, direction) is { } scene) CallUp(scene);
        else SetStatus("No scenes yet.", error: true);
    }

    private void AddScene()
    {
        var name = InputDialog.Show(this, "New scene", "Name for this setup:", Scenes.NextName(Settings));
        if (string.IsNullOrWhiteSpace(name)) return;
        var scene = Scenes.Capture(name.Trim(), _engine.Config.Routes);
        Settings.List.Add(scene);
        Settings.Current = scene.Id;
        Save();
        SetStatus($"Saved \"{scene.Name}\" with {scene.Routes.Count} wire(s).", error: false);
        Rebuild();
    }

    private void ShowSceneMenu(Scene scene, Control at)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripLabel(scene.Name) { Font = new Font(Font, FontStyle.Bold) });
        menu.Items.Add("Call up", null, (_, _) => CallUp(scene));
        menu.Items.Add("Update with the current wires", null, (_, _) =>
        {
            Scenes.Update(scene, _engine.Config.Routes);
            Settings.Current = scene.Id;
            Save();
            Rebuild();
            SetStatus($"\"{scene.Name}\" now holds the current wires.", error: false);
        });
        menu.Items.Add("Rename…", null, (_, _) =>
        {
            var name = InputDialog.Show(this, "Rename scene", "Name:", scene.Name);
            if (string.IsNullOrWhiteSpace(name)) return;
            scene.Name = name.Trim();
            Save();
            Rebuild();
        });
        menu.Items.Add(new ToolStripSeparator());

        var flow8 = new ToolStripMenuItem("FLOW 8 snapshot");
        flow8.DropDownItems.Add(new ToolStripMenuItem("None (leave the mixer alone)", null, (_, _) => SetFlow8(scene, null)) { Checked = scene.Flow8Snapshot == null });
        for (int n = 1; n <= 15; n++)
        {
            int number = n;
            flow8.DropDownItems.Add(new ToolStripMenuItem($"Snapshot {n}", null, (_, _) => SetFlow8(scene, number)) { Checked = scene.Flow8Snapshot == n });
        }
        menu.Items.Add(flow8);

        var rc5 = new ToolStripMenuItem("RC-5 memory");
        rc5.DropDownItems.Add(new ToolStripMenuItem("None (leave the looper alone)", null, (_, _) => SetRc5(scene, null)) { Checked = scene.Rc5Memory == null });
        rc5.DropDownItems.Add(scene.Rc5Memory is { } m ? $"Memory {m} (change…)" : "Memory…", null, (_, _) =>
        {
            var answer = InputDialog.Show(this, "RC-5 memory", "Memory to select with this scene (1–99):", (scene.Rc5Memory ?? 1).ToString());
            if (int.TryParse(answer, out var memory)) SetRc5(scene, Math.Clamp(memory, 1, Rc5.Memories));
        });
        menu.Items.Add(rc5);

        var tempo = new ToolStripMenuItem("Tempo (MIDI clock)");
        tempo.DropDownItems.Add(new ToolStripMenuItem("None (keep the current tempo)", null, (_, _) => { scene.Bpm = null; Save(); Rebuild(); }) { Checked = scene.Bpm == null });
        tempo.DropDownItems.Add(scene.Bpm is { } b ? $"{b:0.#} BPM (change…)" : "Set BPM…", null, (_, _) =>
        {
            var answer = InputDialog.Show(this, "Scene tempo", $"BPM for this scene ({Rc5.MinBpm}–{Rc5.MaxBpm}):", (scene.Bpm ?? _engine.Config.Clock.Bpm).ToString("0.#"));
            if (double.TryParse(answer?.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value))
            {
                scene.Bpm = Math.Round(Math.Clamp(value, Rc5.MinBpm, Rc5.MaxBpm), 1);
                Save();
                Rebuild();
            }
        });
        menu.Items.Add(tempo);
        menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add("Call up from a key, pad, footswitch or program change… (learn)", null, (_, _) =>
        {
            _learning = scene.Id.ToString();
            SetStatus($"Press the key, pad or footswitch (or send the program change) that should call up \"{scene.Name}\"…", error: false);
        });
        if (scene.Trigger != null)
            menu.Items.Add("Forget its key / footswitch", null, (_, _) => { scene.Trigger = null; Save(); Rebuild(); });
        menu.Items.Add(new ToolStripSeparator());

        int index = Settings.List.IndexOf(scene);
        menu.Items.Add(new ToolStripMenuItem("Move left", null, (_, _) => MoveScene(scene, -1)) { Enabled = index > 0 });
        menu.Items.Add(new ToolStripMenuItem("Move right", null, (_, _) => MoveScene(scene, +1)) { Enabled = index < Settings.List.Count - 1 });
        menu.Items.Add("Delete…", null, (_, _) =>
        {
            if (MessageBox.Show(this, $"Delete the scene \"{scene.Name}\"? The current wires stay as they are.", "Delete scene",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            Settings.List.Remove(scene);
            if (Settings.Current == scene.Id) Settings.Current = null;
            Save();
            Rebuild();
        });
        menu.Show(at, new Point(at.Width / 2, at.Height / 2));
    }

    private void SetFlow8(Scene scene, int? snapshot)
    {
        scene.Flow8Snapshot = snapshot;
        Save();
        Rebuild();
    }

    private void SetRc5(Scene scene, int? memory)
    {
        scene.Rc5Memory = memory;
        Save();
        Rebuild();
    }

    private void MoveScene(Scene scene, int by)
    {
        int index = Settings.List.IndexOf(scene), to = index + by;
        if (index < 0 || to < 0 || to >= Settings.List.Count) return;
        Settings.List.RemoveAt(index);
        Settings.List.Insert(to, scene);
        Save();
        Rebuild();
    }

    private void ShowStepMenu(Control at)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripLabel("Step through scenes from a footswitch, pad or key") { Font = new Font(Font, FontStyle.Bold) });
        AddStep(menu, "next", "Next scene", Settings.NextTrigger, () => Settings.NextTrigger = null);
        AddStep(menu, "previous", "Previous scene", Settings.PreviousTrigger, () => Settings.PreviousTrigger = null);
        menu.Show(at, new Point(0, at.Height));
    }

    private void AddStep(ContextMenuStrip menu, string id, string label, string? trigger, Action forget)
    {
        menu.Items.Add(trigger == null ? $"{label}: learn…" : $"{label}: {TriggerText(trigger)} (learn again…)", null, (_, _) =>
        {
            _learning = id;
            SetStatus($"Press the footswitch, pad or key for \"{label.ToLowerInvariant()}\"…", error: false);
        });
        if (trigger != null) menu.Items.Add($"{label}: forget", null, (_, _) => { forget(); Save(); Rebuild(); });
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_active && !(ActiveControl is TextBoxBase))
        {
            if (keyData is >= Keys.D1 and <= Keys.D9 or >= Keys.NumPad1 and <= Keys.NumPad9)
            {
                int index = keyData >= Keys.NumPad1 ? keyData - Keys.NumPad1 : keyData - Keys.D1;
                if (index < Settings.List.Count) CallUp(Settings.List[index]);
                return true;
            }
            if (keyData == Keys.Right) { Step(+1); return true; }
            if (keyData == Keys.Left) { Step(-1); return true; }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ---- MIDI triggers (driver thread) ---------------------------------------------------------

    private void OnShort(string input, int message)
    {
        if (!_hasTriggers && _learning == null) return;
        if ((message & 0xF0) is not (0x90 or 0xB0 or 0xC0) || !Rc5.IsPress(message)) return;
        string key = Rc5.TriggerOf(input, message);
        try { BeginInvoke(() => OnTrigger(key)); } catch (InvalidOperationException) { }
    }

    private void OnTrigger(string key)
    {
        if (_learning is { } learning)
        {
            _learning = null;
            // One control does one thing here: take it off whatever used it before.
            if (Settings.NextTrigger == key) Settings.NextTrigger = null;
            if (Settings.PreviousTrigger == key) Settings.PreviousTrigger = null;
            foreach (var s in Settings.List.Where(s => s.Trigger == key)) s.Trigger = null;

            if (learning == "next") Settings.NextTrigger = key;
            else if (learning == "previous") Settings.PreviousTrigger = key;
            else if (Settings.List.FirstOrDefault(s => s.Id.ToString() == learning) is { } scene) scene.Trigger = key;
            Save();
            Rebuild();
            SetStatus($"Learned: {TriggerText(key)}.", error: false);
            return;
        }
        if (key == Settings.NextTrigger) Step(+1);
        else if (key == Settings.PreviousTrigger) Step(-1);
        else if (Settings.List.FirstOrDefault(s => s.Trigger == key) is { } scene) CallUp(scene);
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
            0xC0 => $"program {int.Parse(parts[2]) + 1}",
            _ => parts[2],
        };
        return $"{what} ch {(status & 0x0F) + 1} · {parts[0]}";
    }

    private void SetStatus(string text, bool error)
    {
        _status.Text = text;
        _status.ForeColor = error ? Theme.Error : Theme.SubText;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _engine.ShortArrived -= OnShort;
        base.Dispose(disposing);
    }
}
