using MidiHub.Core;

namespace MidiHub.UI;

/// <summary>Settings: which modules are on, and how the app starts and minimizes.</summary>
internal sealed class SettingsForm : Form
{
    private readonly HubConfig _config;
    private readonly Dictionary<string, CheckBox> _modules = new();
    private readonly CheckBox _tray = new() { Text = "Minimize to the notification area (keeps running next to the clock)", AutoSize = true };
    private readonly CheckBox _startMinimized = new() { Text = "Start minimized", AutoSize = true };
    private readonly CheckBox _startWithWindows = new() { Text = "Start with Windows", AutoSize = true };

    public SettingsForm(HubConfig config)
    {
        _config = config;
        Text = "Settings — Music Hub";
        Icon = AppIcon.Load();
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont ?? Font;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(560, 200);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var layout = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            Padding = new Padding(16, 12, 16, 12),
            Dock = DockStyle.Fill,
        };

        layout.Controls.Add(Heading("Modules"));
        foreach (var module in HubModules.All)
        {
            var box = new CheckBox
            {
                Text = module.Name,
                AutoSize = true,
                Checked = config.IsModuleOn(module.Id),
                Font = new Font(Font, FontStyle.Bold),
                Margin = new Padding(0, 6, 0, 0),
            };
            _modules[module.Id] = box;
            layout.Controls.Add(box);
            layout.Controls.Add(new Label
            {
                Text = module.Description,
                AutoSize = true,
                MaximumSize = new Size(520, 0),
                ForeColor = SystemColors.GrayText,
                Margin = new Padding(20, 0, 0, 4),
            });
        }
        layout.Controls.Add(new Label
        {
            Text = "Tip: the ⧉ button next to a module opens it in its own window, for example on a second screen.",
            AutoSize = true,
            MaximumSize = new Size(520, 0),
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 8, 0, 0),
        });

        layout.Controls.Add(Heading("General"));
        _tray.Checked = config.MinimizeToTray;
        _startMinimized.Checked = config.StartMinimized;
        try { _startWithWindows.Checked = StartupRegistration.IsEnabled(); } catch { _startWithWindows.Enabled = false; }
        layout.Controls.Add(_tray);
        layout.Controls.Add(_startMinimized);
        layout.Controls.Add(_startWithWindows);

        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(90, 30) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(90, 30) };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Width = 520, Margin = new Padding(0, 16, 0, 0) };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        layout.Controls.Add(buttons);
        AcceptButton = ok;
        CancelButton = cancel;
        Controls.Add(layout);

        Theme.Apply(this);
        foreach (var box in _modules.Values.Concat(new[] { _tray, _startMinimized, _startWithWindows })) box.ForeColor = Theme.Text;
        Theme.StyleButton(ok, Theme.Accent);
        ok.Click += (_, _) => Save();
    }

    private static Label Heading(string text) => new()
    {
        Text = text.ToUpperInvariant(),
        AutoSize = true,
        ForeColor = Theme.SubText,
        Font = new Font(Control.DefaultFont.FontFamily, 8.25f, FontStyle.Bold),
        Margin = new Padding(0, 10, 0, 2),
    };

    private void Save()
    {
        foreach (var (id, box) in _modules) _config.SetModule(id, box.Checked);
        _config.MinimizeToTray = _tray.Checked;
        _config.StartMinimized = _startMinimized.Checked;
        if (_startWithWindows.Enabled && _startWithWindows.Checked != SafeIsEnabled())
        {
            try
            {
                StartupRegistration.Set(_startWithWindows.Checked);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Start with Windows", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    private static bool SafeIsEnabled()
    {
        try { return StartupRegistration.IsEnabled(); } catch { return false; }
    }
}
