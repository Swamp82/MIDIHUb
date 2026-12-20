using MidiHub.Core;
using MidiHub.Midi;

namespace MidiHub.UI;

/// <summary>Edits one CC mapping. "Learn" picks up the knob, fader or pedal you move.</summary>
internal sealed class CcMapDialog : Form
{
    private const string AnyInput = "(any input)";
    private const string AnyChannel = "any";

    private readonly HubEngine _engine;
    private readonly CcMap _map;
    private readonly TextBox _name = new() { Width = 300 };
    private readonly ComboBox _input = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
    private readonly ComboBox _inChannel = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 70 };
    private readonly NumericUpDown _inCc = new() { Maximum = 127, Width = 70 };
    private readonly Button _learn = new() { Text = "Learn (move the control)", AutoSize = true };
    private readonly NumericUpDown _inMin = new() { Maximum = 127, Width = 70 };
    private readonly NumericUpDown _inMax = new() { Maximum = 127, Width = 70 };
    private readonly ComboBox _output = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
    private readonly NumericUpDown _outChannel = new() { Minimum = 1, Maximum = 16, Width = 70 };
    private readonly NumericUpDown _outCc = new() { Maximum = 127, Width = 70 };
    private readonly Button _flow8 = new() { Text = "FLOW 8 control…", AutoSize = true };
    private readonly NumericUpDown _outMin = new() { Maximum = 127, Width = 70 };
    private readonly NumericUpDown _outMax = new() { Maximum = 127, Width = 70 };
    private readonly CheckBox _invert = new() { Text = "Invert (turning up sends down)", AutoSize = true };
    private readonly Label _note = new() { AutoSize = true, MaximumSize = new Size(460, 0) };
    private bool _learning;

    public CcMapDialog(HubEngine engine, CcMap map)
    {
        _engine = engine;
        _map = map;
        Text = "CC mapping";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);
        Font = SystemFonts.MessageBoxFont ?? Control.DefaultFont;

        var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill };
        void Row(string label, params Control[] controls)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Padding = new Padding(0, 6, 8, 0) });
            var flow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            flow.Controls.AddRange(controls);
            grid.Controls.Add(flow);
        }
        Label Small(string text) => new() { Text = text, AutoSize = true, Padding = new Padding(4, 6, 4, 0) };

        _inChannel.Items.Add(AnyChannel);
        for (int c = 1; c <= 16; c++) _inChannel.Items.Add(c.ToString());
        _input.Items.Add(AnyInput);
        foreach (var i in engine.AllInputNames()) _input.Items.Add(i);
        if (map.Input != null && !_input.Items.Contains(map.Input)) _input.Items.Add(map.Input);
        foreach (var o in engine.AllOutputNames()) _output.Items.Add(o);
        if (map.Output.Length > 0 && !_output.Items.Contains(map.Output)) _output.Items.Add(map.Output);

        Row("Name:", _name);
        Row("From:", _input);
        Row("", Small("channel"), _inChannel, Small("CC"), _inCc, _learn);
        Row("Use the range:", _inMin, Small("to"), _inMax);
        Row("To:", _output);
        Row("", Small("channel"), _outChannel, Small("CC"), _outCc, _flow8);
        Row("Send the range:", _outMin, Small("to"), _outMax);
        Row("", _invert);
        Row("", _note);

        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(80, 0) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(80, 0) };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Bottom };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        Controls.Add(grid);
        Controls.Add(buttons);
        AcceptButton = ok;
        CancelButton = cancel;
        Theme.Apply(this);
        Theme.StyleButton(ok, Theme.Accent);
        _note.ForeColor = Theme.SubText;

        _name.Text = map.Name;
        _input.SelectedItem = map.Input ?? AnyInput;
        _inChannel.SelectedIndex = map.InChannel;
        _inCc.Value = map.InCc;
        _inMin.Value = map.InMin;
        _inMax.Value = map.InMax;
        _output.SelectedItem = map.Output.Length > 0 ? map.Output : _output.Items.Cast<string>().FirstOrDefault(Flow8.IsFlow8);
        _outChannel.Value = map.OutChannel;
        _outCc.Value = map.OutCc;
        _outMin.Value = map.OutMin;
        _outMax.Value = map.OutMax;
        _invert.Checked = map.Invert;
        _note.Text = "Tip: the control still does its usual job on wires from that device. "
                   + "Remove its wire, or untick \"Control change\" in the wire's settings, if it shouldn't.";

        _learn.Click += (_, _) =>
        {
            _learning = true;
            _learn.Text = "Move the knob, fader or pedal…";
        };
        _flow8.Click += (_, _) => ShowFlow8Menu();
        _engine.ShortArrived += OnShort;
        FormClosed += (_, _) => _engine.ShortArrived -= OnShort;
        FormClosing += (_, e) =>
        {
            if (DialogResult != DialogResult.OK) return;
            if (_output.SelectedItem is not string) { MessageBox.Show(this, "Choose where to send it (To).", Text); e.Cancel = true; return; }
            Store();
        };
    }

    private void OnShort(string input, int message)
    {
        if (!_learning || (message & 0xF0) != 0xB0) return;
        _learning = false;
        try
        {
            BeginInvoke(() =>
            {
                _input.SelectedItem = input;
                _inChannel.SelectedIndex = (message & 0x0F) + 1;
                _inCc.Value = (message >> 8) & 0x7F;
                _learn.Text = "Learn (move the control)";
                if (_name.Text.Length == 0) _name.Text = $"{input} CC {(message >> 8) & 0x7F}";
            });
        }
        catch (InvalidOperationException) { }
    }

    private void ShowFlow8Menu()
    {
        var menu = new ContextMenuStrip();
        foreach (var target in CcMapping.Flow8Targets)
        {
            var t = target;
            menu.Items.Add(t.Name, null, (_, _) =>
            {
                _outChannel.Value = t.Channel;
                _outCc.Value = t.Cc;
                _outMin.Value = 0;
                _outMax.Value = t.Max;
                if (_output.SelectedItem is not string o || !Flow8.IsFlow8(o))
                {
                    var flow8 = _output.Items.Cast<string>().FirstOrDefault(Flow8.IsFlow8);
                    if (flow8 != null) _output.SelectedItem = flow8;
                }
                if (_name.Text.Length == 0 || _name.Text.Contains(" CC ")) _name.Text = $"FLOW 8 {t.Name}";
            });
        }
        menu.Show(_flow8, new Point(0, _flow8.Height));
    }

    private void Store()
    {
        _map.Name = _name.Text.Trim();
        _map.Input = _input.SelectedItem as string is { } i && i != AnyInput ? i : null;
        _map.InChannel = Math.Max(0, _inChannel.SelectedIndex);
        _map.InCc = (int)_inCc.Value;
        _map.InMin = (int)_inMin.Value;
        _map.InMax = (int)_inMax.Value;
        _map.Output = (string)_output.SelectedItem!;
        _map.OutChannel = (int)_outChannel.Value;
        _map.OutCc = (int)_outCc.Value;
        _map.OutMin = (int)_outMin.Value;
        _map.OutMax = (int)_outMax.Value;
        _map.Invert = _invert.Checked;
        _map.Normalize();
    }
}
