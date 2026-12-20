using MidiHub.Core;
using MidiHub.Midi;

namespace MidiHub.UI;

/// <summary>The CC mapping module: a list of mappings, each turning one controller into another.</summary>
internal sealed class CcMapPanel : UserControl, IModulePage
{
    private readonly HubEngine _engine;
    private readonly Action _save;
    private readonly ListView _list = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        CheckBoxes = true,
        MultiSelect = false,
        BorderStyle = BorderStyle.None,
        HeaderStyle = ColumnHeaderStyle.Nonclickable,
    };
    private readonly Label _status = new() { AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
    private bool _active;
    private bool _filling;

    private List<CcMap> Maps => _engine.Config.CcMaps;

    public CcMapPanel(HubEngine engine, Action save)
    {
        _engine = engine;
        _save = save;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(10, 8, 10, 0), WrapContents = false };
        var add = new Button { Text = "＋  Add mapping…", AutoSize = true };
        add.Click += (_, _) => Add();
        var edit = new Button { Text = "Edit…", AutoSize = true };
        edit.Click += (_, _) => { if (Selected is { } m) Edit(m); };
        var duplicate = new Button { Text = "Duplicate", AutoSize = true };
        duplicate.Click += (_, _) => { if (Selected is { } m) Duplicate(m); };
        var delete = new Button { Text = "Delete", AutoSize = true };
        delete.Click += (_, _) => { if (Selected is { } m) Delete(m); };
        bar.Controls.AddRange(new Control[] { add, edit, duplicate, delete, _status });

        _list.Columns.Add("On / name", 200);
        _list.Columns.Add("From", 260);
        _list.Columns.Add("To", 260);
        _list.Columns.Add("Range", 150);
        _list.Columns.Add("Now", 110);
        _list.DoubleClick += (_, _) => { if (Selected is { } m) Edit(m); };
        _list.ItemChecked += (_, e) =>
        {
            if (_filling || e.Item.Tag is not CcMap m) return;
            m.Enabled = e.Item.Checked;
            Changed();
        };
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete && Selected is { } m) Delete(m); };

        var hint = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 40,
            Padding = new Padding(10, 2, 10, 2),
            ForeColor = SystemColors.GrayText,
            Text = "Each mapping turns a knob, fader or pedal into another controller, on any device, with its range rescaled "
                 + "(e.g. 0–127 → 20–100) or inverted. Use \"FLOW 8 control…\" in the editor to move a mixer fader from a keyboard knob.",
        };

        Controls.Add(_list);
        Controls.Add(hint);
        Controls.Add(bar);
        Theme.Apply(this);
        Theme.StyleButton(add, Theme.Accent);
        _list.BackColor = Theme.Surface;
        _list.ForeColor = Theme.Text;

        var timer = new System.Windows.Forms.Timer { Interval = 150 };
        timer.Tick += (_, _) => { if (_active) ShowValues(); };
        timer.Start();
        Disposed += (_, _) => timer.Dispose();
        Fill();
    }

    private CcMap? Selected => _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as CcMap : null;

    public void SetActive(bool active)
    {
        if (active == _active) return;
        _active = active;
        _engine.SetCcMaps(active ? Maps : Array.Empty<CcMap>());
        if (active) ShowProblems();
    }

    public void DevicesChanged()
    {
        if (!_active) return;
        _engine.SetCcMaps(Maps);
        Fill();
        ShowProblems();
    }

    private void Changed()
    {
        _save();
        if (_active) _engine.SetCcMaps(Maps);
        Fill();
        ShowProblems();
    }

    private void Add()
    {
        var map = new CcMap();
        using var dialog = new CcMapDialog(_engine, map);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        Maps.Add(map);
        Changed();
    }

    private void Edit(CcMap map)
    {
        var copy = map.Copy();
        using var dialog = new CcMapDialog(_engine, copy);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        int index = Maps.IndexOf(map);
        if (index >= 0) Maps[index] = copy;
        Changed();
    }

    private void Duplicate(CcMap map)
    {
        var copy = map.Copy();
        copy.Id = Guid.NewGuid();
        copy.Name = map.Name.Length > 0 ? map.Name + " (copy)" : "";
        Maps.Insert(Maps.IndexOf(map) + 1, copy);
        Changed();
    }

    private void Delete(CcMap map)
    {
        Maps.Remove(map);
        Changed();
    }

    private void Fill()
    {
        _filling = true;
        var selected = Selected?.Id;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var m in Maps)
        {
            var item = new ListViewItem(m.Name.Length > 0 ? m.Name : $"CC {m.InCc} → CC {m.OutCc}") { Checked = m.Enabled, Tag = m };
            item.SubItems.Add($"{m.Input ?? "any input"} · {(m.InChannel == 0 ? "any ch" : "ch " + m.InChannel)} · CC {m.InCc}");
            item.SubItems.Add($"{m.Output} · ch {m.OutChannel} · CC {m.OutCc}");
            item.SubItems.Add($"{m.InMin}–{m.InMax} → {(m.Invert ? $"{m.OutMax}–{m.OutMin}" : $"{m.OutMin}–{m.OutMax}")}");
            item.SubItems.Add("");
            if (!_engine.AvailableOutputs.Any(d => d.Name == m.Output)) item.ForeColor = Theme.SubText;
            _list.Items.Add(item);
            if (m.Id == selected) item.Selected = true;
        }
        _list.EndUpdate();
        _filling = false;
    }

    private void ShowValues()
    {
        long now = Environment.TickCount64;
        foreach (ListViewItem item in _list.Items)
        {
            if (item.Tag is not CcMap m) continue;
            string text = _engine.CcMapLast(m.Id) is { } last ? $"{last.In} → {last.Out}" : "";
            bool recent = _engine.CcMapLast(m.Id) is { } l && now - l.When < 300;
            if (item.SubItems[4].Text != text) item.SubItems[4].Text = text;
            var color = recent ? Theme.Activity : Theme.Text;
            if (item.SubItems[4].ForeColor != color) { item.UseItemStyleForSubItems = false; item.SubItems[4].ForeColor = color; }
        }
    }

    private void ShowProblems()
    {
        if (Maps.Count == 0) { SetStatus("No mappings yet: click ＋ Add mapping.", error: false); return; }
        var outs = _engine.AvailableOutputs.Select(d => d.Name).ToHashSet();
        int missing = Maps.Count(m => m.Enabled && !outs.Contains(m.Output));
        if (missing > 0) SetStatus($"{missing} mapping(s) send to a device that isn't connected (shown grey).", error: true);
        else if (!_engine.RoutingEnabled) SetStatus("Mappings work even with the MIDI routing module off.", error: false);
        else SetStatus($"{Maps.Count(m => m.Enabled)} mapping(s) on.", error: false);
    }

    private void SetStatus(string text, bool error)
    {
        _status.Text = text;
        _status.ForeColor = error ? Theme.Error : Theme.SubText;
    }
}
