using MidiHub.Core;
using MidiHub.Midi;

namespace MidiHub.UI;

/// <summary>Dialog for one route: devices, channels, keyboard split, transpose, velocity and message filters.</summary>
public sealed class RouteEditorForm : Form
{
    private sealed record DeviceItem(string Name, string Display)
    {
        public override string ToString() => Display;
    }

    private readonly HubEngine _engine;
    private readonly Route _route;

    private readonly TextBox _name = new() { Dock = DockStyle.Fill };
    private readonly CheckBox _enabled = new() { Text = "Enabled", AutoSize = true };
    private readonly ComboBox _input = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly ComboBox _output = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly ComboBox _inChannel = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    private readonly ComboBox _outChannel = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    private readonly NumericUpDown _low = new() { Minimum = 0, Maximum = 127, Width = 70 };
    private readonly NumericUpDown _high = new() { Minimum = 0, Maximum = 127, Width = 70 };
    private readonly Label _lowName = new() { AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 6, 0, 0) };
    private readonly Label _highName = new() { AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 6, 0, 0) };
    private readonly Button _learnLow = new() { Text = "Learn", AutoSize = true };
    private readonly Button _learnHigh = new() { Text = "Learn", AutoSize = true };
    private readonly NumericUpDown _transpose = new() { Minimum = -48, Maximum = 48, Width = 70 };
    private readonly NumericUpDown _velScale = new() { Minimum = 1, Maximum = 200, Width = 70 };
    private readonly NumericUpDown _velFixed = new() { Minimum = 0, Maximum = 127, Width = 70 };
    private readonly CheckedListBox _filters = new() { CheckOnClick = true, Dock = DockStyle.Fill, IntegralHeight = false };

    private NumericUpDown? _learning;

    /// <param name="route">Edited in place only when the user presses OK.</param>
    public RouteEditorForm(HubEngine engine, Route route, bool isNew)
    {
        _engine = engine;
        _route = route;

        Text = isNew ? "New route" : "Edit route";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);
        Font = SystemFonts.MessageBoxFont ?? Font;

        BuildLayout();
        LoadRoute();
    }

    private void BuildLayout()
    {
        var grid = new TableLayoutPanel
        {
            ColumnCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 420));

        void Row(string label, Control control)
        {
            grid.RowCount++;
            grid.Controls.Add(new Label
            {
                Text = label,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Padding = new Padding(0, 6, 8, 0),
            });
            grid.Controls.Add(control);
        }

        static FlowLayoutPanel Flow(params Control[] controls)
        {
            var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty, Dock = DockStyle.Fill };
            f.Controls.AddRange(controls);
            return f;
        }

        static Label Hint(string text) => new()
        {
            Text = text,
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Anchor = AnchorStyles.Left,
            Padding = new Padding(0, 6, 0, 0),
        };

        Row("Name (optional)", _name);
        Row("", _enabled);
        Row("From (input)", _input);
        Row("To (output)", _output);
        Row("Input channel", _inChannel);
        Row("Send on channel", _outChannel);
        Row("Lowest key", Flow(_low, _lowName, _learnLow));
        Row("Highest key", Flow(_high, _highName, _learnHigh));
        Row("Transpose", Flow(_transpose, Hint("semitones (±12 = one octave)")));
        Row("Velocity", Flow(_velScale, Hint("% of what you play")));
        Row("Fixed velocity", Flow(_velFixed, Hint("0 = off; otherwise every note uses this velocity")));

        _filters.Height = 200;
        var filterBox = new GroupBox { Text = "Messages to pass through", Dock = DockStyle.Fill, Height = 230, Padding = new Padding(8) };
        filterBox.Controls.Add(_filters);
        grid.RowCount++;
        grid.Controls.Add(filterBox);
        grid.SetColumnSpan(filterBox, 2);

        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(90, 0) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(90, 0) };
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Dock = DockStyle.Fill,
            Padding = new Padding(0, 8, 0, 0),
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        grid.RowCount++;
        grid.Controls.Add(buttons);
        grid.SetColumnSpan(buttons, 2);

        Controls.Add(grid);
        AcceptButton = ok;
        Theme.Apply(this);
        CancelButton = cancel;

        _inChannel.Items.Add("All channels");
        _outChannel.Items.Add("Same as input");
        for (int i = 1; i <= 16; i++)
        {
            _inChannel.Items.Add($"Channel {i}");
            _outChannel.Items.Add($"Channel {i}");
        }

        foreach (var (_, label) in MidiText.FilterLabels) _filters.Items.Add(label);

        _low.ValueChanged += (_, _) => _lowName.Text = MidiText.NoteName((int)_low.Value);
        _high.ValueChanged += (_, _) => _highName.Text = MidiText.NoteName((int)_high.Value);
        _velFixed.ValueChanged += (_, _) => _velScale.Enabled = _velFixed.Value == 0;
        _learnLow.Click += (_, _) => StartLearning(_low, _learnLow);
        _learnHigh.Click += (_, _) => StartLearning(_high, _learnHigh);
        ok.Click += (_, _) => SaveRoute();
        FormClosed += (_, _) => _engine.NoteLearner = null;

        var tip = new ToolTip();
        tip.SetToolTip(_learnLow, "Click, then press a key on the input keyboard.");
        tip.SetToolTip(_learnHigh, "Click, then press a key on the input keyboard.");
        tip.SetToolTip(_inChannel, "Only messages on this channel go through this route.");
        tip.SetToolTip(_outChannel, "Re-channel everything this route sends (useful when two keyboards play one multitimbral synth).");
    }

    private void LoadRoute()
    {
        _name.Text = _route.Name;
        _enabled.Checked = _route.Enabled;

        FillDevices(_input, _engine.AllInputNames(), _route.Input);
        FillDevices(_output, _engine.AllOutputNames(), _route.Output);

        _inChannel.SelectedIndex = _route.InputChannel;
        _outChannel.SelectedIndex = _route.OutputChannel;
        _low.Value = _route.LowNote;
        _high.Value = _route.HighNote;
        _lowName.Text = MidiText.NoteName(_route.LowNote);
        _highName.Text = MidiText.NoteName(_route.HighNote);
        _transpose.Value = _route.Transpose;
        _velScale.Value = _route.VelocityScale;
        _velFixed.Value = _route.FixedVelocity;
        _velScale.Enabled = _route.FixedVelocity == 0;

        for (int i = 0; i < MidiText.FilterLabels.Length; i++)
            _filters.SetItemChecked(i, (_route.Pass & MidiText.FilterLabels[i].Flag) != 0);
    }

    private void FillDevices(ComboBox box, List<string> names, string selected)
    {
        box.Items.Clear();
        foreach (var n in names)
        {
            var status = box == _input ? _engine.InputStatus(n) : _engine.OutputStatus(n);
            var suffix = status.State == DeviceState.Offline ? "  (not connected)" : "";
            var key = box == _input ? BoardKeys.Input(n) : BoardKeys.Output(n);
            box.Items.Add(new DeviceItem(n, _engine.Config.DisplayNameOf(key) + suffix));
        }
        int index = names.IndexOf(selected);
        if (index >= 0) box.SelectedIndex = index;
        else if (box.Items.Count > 0) box.SelectedIndex = 0;
    }

    private void StartLearning(NumericUpDown target, Button button)
    {
        if (_learning != null) StopLearning();
        _learning = target;
        button.Text = "Press a key…";
        string? wanted = (_input.SelectedItem as DeviceItem)?.Name;

        _engine.NoteLearner = (input, note) =>
        {
            if (wanted != null && input != wanted) return;
            try
            {
                BeginInvoke(() =>
                {
                    if (_learning == null) return;
                    _learning.Value = note;
                    StopLearning();
                });
            }
            catch (InvalidOperationException) { } // form already closed
        };
    }

    private void StopLearning()
    {
        _engine.NoteLearner = null;
        _learning = null;
        _learnLow.Text = "Learn";
        _learnHigh.Text = "Learn";
    }

    private void SaveRoute()
    {
        _route.Name = _name.Text.Trim();
        _route.Enabled = _enabled.Checked;
        _route.Input = (_input.SelectedItem as DeviceItem)?.Name ?? "";
        _route.Output = (_output.SelectedItem as DeviceItem)?.Name ?? "";
        _route.InputChannel = _inChannel.SelectedIndex;
        _route.OutputChannel = _outChannel.SelectedIndex;
        _route.LowNote = (int)Math.Min(_low.Value, _high.Value);
        _route.HighNote = (int)Math.Max(_low.Value, _high.Value);
        _route.Transpose = (int)_transpose.Value;
        _route.VelocityScale = (int)_velScale.Value;
        _route.FixedVelocity = (int)_velFixed.Value;

        var pass = MessageFilter.None;
        for (int i = 0; i < MidiText.FilterLabels.Length; i++)
            if (_filters.GetItemChecked(i)) pass |= MidiText.FilterLabels[i].Flag;
        _route.Pass = pass;
    }
}
