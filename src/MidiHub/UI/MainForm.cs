using System.Text;
using MidiHub.Core;
using MidiHub.Midi;

namespace MidiHub.UI;

public sealed class MainForm : Form
{
    private const int WM_DEVICECHANGE = 0x0219;
    private const int MonitorMaxLines = 1500;
    private const int ActivityFlashMs = 120;

    private static readonly Color ActivityColor = Color.FromArgb(46, 110, 64);
    private static readonly Color ErrorColor = Color.FromArgb(110, 40, 44);
    private static readonly Color OfflineColor = Color.FromArgb(44, 46, 54);
    private static readonly Color CustomRouteColor = Color.FromArgb(36, 52, 88);

    private readonly HubEngine _engine;
    private readonly string _configPath;
    private readonly bool _startMinimized;

    private readonly DataGridView _matrix = new();
    private readonly ListView _routes = new();
    private readonly ListBox _monitor = new();
    private readonly CheckBox _monitorPause = new() { Text = "Pause", AutoSize = true };
    private readonly CheckBox _monitorHideClock = new() { Text = "Hide clock && active sensing", AutoSize = true };
    private readonly CheckBox _monitorOutgoing = new() { Text = "Show outgoing (OUT)", AutoSize = true, Checked = true };
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripStatusLabel _counts = new();
    private readonly NotifyIcon _tray = new();
    private readonly ToolTip _toolTip = new();

    private readonly System.Windows.Forms.Timer _uiTimer = new() { Interval = 40 };
    private readonly System.Windows.Forms.Timer _deviceDebounce = new() { Interval = 800 };
    private readonly System.Windows.Forms.Timer _devicePoll = new() { Interval = 2000 };
    private readonly System.Windows.Forms.Timer _saveDebounce = new() { Interval = 600 };

    private ToolStripMenuItem _openAllInputsItem = null!;
    private ToolStripMenuItem _trayItem = null!;
    private ToolStripMenuItem _startMinItem = null!;
    private ToolStripMenuItem _startupItem = null!;

    private List<string> _matrixInputs = new();
    private List<string> _matrixOutputs = new();
    private readonly Dictionary<string, Color> _headerColors = new();
    private bool _populatingRoutes;
    private (int inputs, int outputs) _lastDeviceCounts;
    private bool _exiting;

    private readonly PatchCanvas _canvas;
    private readonly DevicePanel _devices;
    private readonly HashSet<string> _knownDevices = new();
    private readonly HashSet<string> _newDevices = new();

    public MainForm(HubEngine engine, string configPath, bool startMinimized)
    {
        _engine = engine;
        _configPath = configPath;
        _startMinimized = startMinimized;

        Text = "MIDI Hub";
        Icon = AppIcon.Load();
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont ?? Font;
        MinimumSize = new Size(820, 560);
        Size = new Size(1180, 800);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Theme.DarkTitleBar(this);
        ToolStripManager.Renderer = new DarkToolStripRenderer();

        _canvas = new PatchCanvas(engine) { Dock = DockStyle.Fill };
        _canvas.StyleRequested += EditStyle;

        _devices = new DevicePanel(engine) { Dock = DockStyle.Fill };
        _devices.RevealRequested += key => _canvas.Reveal(key);
        _devices.PlaceRequested += key => _canvas.PlaceDevice(key);
        _devices.StyleRequested += EditStyle;
        _devices.RenameRequested += RenameDevice;
        _devices.TestNoteRequested += output => SendTestNote(output, 1);
        _canvas.RoutesChanged += ApplyAndRefresh;
        _canvas.BoardChanged += () => { PopulatePalette(); MarkDirty(); };
        _canvas.EditRouteRequested += EditRoute;
        _canvas.AddRouteRequested += (i, o) => AddRoute(i, o);
        _canvas.RenameRequested += RenameDevice;
        _canvas.TestNoteRequested += SendTestNote;
        _canvas.Flow8Requested += OpenFlow8;
        _canvas.ResetControllersRequested += output =>
        {
            var error = _engine.ResetControllers(output);
            SetStatus(error == null
                ? $"Reset controllers and set volume/expression to full on all 16 channels of {_engine.Config.OutputName(output)}."
                : $"Could not send to {_engine.Config.OutputName(output)}: {error}");
        };

        BuildMenu();
        BuildLayout();
        BuildTray();

        _uiTimer.Tick += (_, _) => UiTick();
        _deviceDebounce.Tick += (_, _) => { _deviceDebounce.Stop(); CheckDevices(); };
        _devicePoll.Tick += (_, _) => PollDeviceCounts();
        _saveDebounce.Tick += (_, _) => { _saveDebounce.Stop(); SaveConfig(); };

        Load += (_, _) => OnLoaded();
        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized && _engine.Config.MinimizeToTray) HideToTray();
        };
        FormClosing += OnClosing;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.F5) { CheckDevices(force: true); e.Handled = true; }
            if (e.KeyCode == Keys.Pause || (e.Control && e.KeyCode == Keys.P)) { DoPanic(); e.Handled = true; }
        };
    }

    // ---------------------------------------------------------------- layout

    private void BuildMenu()
    {
        var menu = new MenuStrip();

        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.Add("&Open preset…", null, (_, _) => LoadPreset());
        file.DropDownItems.Add("&Save preset as…", null, (_, _) => SavePreset());
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add("Open &settings folder", null, (_, _) => OpenSettingsFolder());
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add("E&xit", null, (_, _) => ExitApp());

        var routes = new ToolStripMenuItem("&Routes");
        routes.DropDownItems.Add("&Add route…", null, (_, _) => AddRoute(null, null));
        routes.DropDownItems.Add("Connect &every input to every output", null, (_, _) => ConnectAll());
        routes.DropDownItems.Add("&Remove all routes…", null, (_, _) => RemoveAllRoutes());
        routes.DropDownItems.Add(new ToolStripSeparator());
        routes.DropDownItems.Add(new ToolStripMenuItem("&Panic (all notes off)", null, (_, _) => DoPanic())
        {
            ShortcutKeyDisplayString = "Ctrl+P",
        });

        var devices = new ToolStripMenuItem("&Devices");
        devices.DropDownItems.Add(new ToolStripMenuItem("&Rescan devices", null, (_, _) => CheckDevices(force: true))
        {
            ShortcutKeyDisplayString = "F5",
        });
        _openAllInputsItem = new ToolStripMenuItem("&Listen to all inputs (activity lights && monitor)", null, (_, _) =>
        {
            _engine.Config.OpenAllInputs = !_engine.Config.OpenAllInputs;
            _openAllInputsItem.Checked = _engine.Config.OpenAllInputs;
            ApplyAndRefresh();
        });
        devices.DropDownItems.Add(_openAllInputsItem);
        devices.DropDownItems.Add(new ToolStripSeparator());
        devices.DropDownItems.Add("Behringer &FLOW 8 mixer…", null, (_, _) => OpenFlow8(null));

        var options = new ToolStripMenuItem("&Options");
        _trayItem = new ToolStripMenuItem("&Minimize to notification area", null, (_, _) =>
        {
            _engine.Config.MinimizeToTray = !_engine.Config.MinimizeToTray;
            _trayItem.Checked = _engine.Config.MinimizeToTray;
            MarkDirty();
        });
        _startMinItem = new ToolStripMenuItem("Start &minimized", null, (_, _) =>
        {
            _engine.Config.StartMinimized = !_engine.Config.StartMinimized;
            _startMinItem.Checked = _engine.Config.StartMinimized;
            MarkDirty();
        });
        _startupItem = new ToolStripMenuItem("Start with &Windows", null, (_, _) =>
        {
            try
            {
                StartupRegistration.Set(!StartupRegistration.IsEnabled());
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Start with Windows", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            _startupItem.Checked = StartupRegistration.IsEnabled();
        });
        options.DropDownItems.AddRange(new ToolStripItem[] { _trayItem, _startMinItem, _startupItem });

        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add("&How to use", null, (_, _) => ShowHelp());
        help.DropDownItems.Add("&About", null, (_, _) => MessageBox.Show(this,
            $"MIDI Hub {Application.ProductVersion}\n\nRoutes, merges and splits MIDI between USB-MIDI keyboards, " +
            "USB-MIDI adapters and any other MIDI port Windows knows about.",
            "About MIDI Hub", MessageBoxButtons.OK, MessageBoxIcon.Information));

        menu.Items.AddRange(new ToolStripItem[] { file, routes, devices, options, help });
        MainMenuStrip = menu;
        Controls.Add(menu);
    }

    private void BuildLayout()
    {
        // --- toolbar
        var toolbar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(8, 4, 8, 4), Font = new Font(Font.FontFamily, Font.Size * 1.05f) };
        var boardView = new ToolStripButton("◉  Board") { Checked = true, CheckOnClick = false };
        var matrixView = new ToolStripButton("▦  Matrix && routes") { CheckOnClick = false };
        toolbar.Items.Add(boardView);
        toolbar.Items.Add(matrixView);
        toolbar.Items.Add(new ToolStripSeparator());
        toolbar.Items.Add(new ToolStripButton("⟳  Rescan devices", null, (_, _) => CheckDevices(force: true)));
        toolbar.Items.Add(new ToolStripSeparator());
        toolbar.Items.Add(new ToolStripButton("＋  Add route…", null, (_, _) => AddRoute(null, null)));
        toolbar.Items.Add(new ToolStripSeparator());
        var panic = new ToolStripButton("■  PANIC", null, (_, _) => DoPanic())
        {
            ForeColor = Color.White,
            BackColor = Theme.Danger,
            Margin = new Padding(0, 1, 0, 1),
            Font = new Font(Font, FontStyle.Bold),
            ToolTipText = "Stop all sounding notes on every output (Ctrl+P)",
            Alignment = ToolStripItemAlignment.Right,
        };
        toolbar.Items.Add(panic);

        // --- matrix
        _matrix.Dock = DockStyle.Fill;
        _matrix.AllowUserToAddRows = false;
        _matrix.AllowUserToDeleteRows = false;
        _matrix.AllowUserToResizeRows = false;
        _matrix.AllowUserToOrderColumns = false;
        _matrix.ReadOnly = true;
        _matrix.MultiSelect = false;
        _matrix.SelectionMode = DataGridViewSelectionMode.CellSelect;
        _matrix.EnableHeadersVisualStyles = false;
        _matrix.BackgroundColor = Theme.Background;
        _matrix.GridColor = Theme.Border;
        _matrix.DefaultCellStyle.BackColor = Theme.Surface;
        _matrix.DefaultCellStyle.ForeColor = Theme.Text;
        _matrix.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Text;
        _matrix.RowHeadersDefaultCellStyle.ForeColor = Theme.Text;
        _matrix.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        _matrix.RowHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        _matrix.BorderStyle = BorderStyle.None;
        _matrix.RowHeadersWidthSizeMode = DataGridViewRowHeadersWidthSizeMode.DisableResizing;
        _matrix.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        _matrix.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.True;
        _matrix.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        _matrix.ColumnHeadersDefaultCellStyle.BackColor = Theme.Surface2;
        _matrix.RowHeadersDefaultCellStyle.BackColor = Theme.Surface2;
        _matrix.ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.Surface2;
        _matrix.RowHeadersDefaultCellStyle.SelectionBackColor = Theme.Surface2;
        _matrix.RowHeadersDefaultCellStyle.Padding = new Padding(14, 0, 0, 0); // room for the activity dot
        _matrix.DefaultCellStyle.SelectionBackColor = _matrix.DefaultCellStyle.BackColor;
        _matrix.RowTemplate.Height = 30;
        _matrix.ShowCellToolTips = true;
        _matrix.CellMouseClick += MatrixMouseClick;
        _matrix.SelectionChanged += (_, _) => _matrix.ClearSelection();
        _matrix.CellPainting += MatrixCellPainting;

        var matrixHint = new Label
        {
            Text = "Rows are inputs (keyboards), columns are outputs. Click a box to connect or disconnect. " +
                   "Right-click for split / channel / transpose settings, or to give a device a nickname.",
            Dock = DockStyle.Top,
            AutoSize = false,
            Height = 38,
            ForeColor = Theme.SubText,
            Padding = new Padding(2, 2, 2, 4),
        };
        var matrixGroup = Theme.Section("Routing matrix  (input → output)");
        matrixGroup.Controls.Add(_matrix);
        matrixGroup.Controls.Add(matrixHint);
        _matrix.BringToFront();

        // --- route list
        _routes.Dock = DockStyle.Fill;
        _routes.View = View.Details;
        _routes.FullRowSelect = true;
        _routes.CheckBoxes = true;
        _routes.HideSelection = false;
        _routes.MultiSelect = true;
        _routes.Columns.Add("On", 40);
        _routes.Columns.Add("From", 150);
        _routes.Columns.Add("To", 150);
        _routes.Columns.Add("Settings", 230);
        _routes.Columns.Add("Name", 100);
        _routes.BackColor = Theme.Surface;
        _routes.ForeColor = Theme.Text;
        _routes.BorderStyle = BorderStyle.None;
        _routes.OwnerDraw = true;
        _routes.DrawItem += (_, e) => e.DrawDefault = true;
        _routes.DrawSubItem += (_, e) => e.DrawDefault = true;
        _routes.DrawColumnHeader += (_, e) =>
        {
            using (var bg = new SolidBrush(Theme.Surface2)) e.Graphics.FillRectangle(bg, e.Bounds);
            using (var line = new Pen(Theme.Border)) e.Graphics.DrawLine(line, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 4);
            TextRenderer.DrawText(e.Graphics, e.Header?.Text ?? "", _routes.Font, Rectangle.Inflate(e.Bounds, -6, 0), Theme.SubText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        };
        _routes.ItemChecked += RouteChecked;
        _routes.DoubleClick += (_, _) => EditSelectedRoute();
        _routes.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete) RemoveSelectedRoutes();
            if (e.KeyCode == Keys.Enter) EditSelectedRoute();
        };

        var routeButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
        routeButtons.Controls.Add(MakeButton("Add…", (_, _) => AddRoute(null, null)));
        routeButtons.Controls.Add(MakeButton("Edit…", (_, _) => EditSelectedRoute()));
        routeButtons.Controls.Add(MakeButton("Duplicate", (_, _) => DuplicateSelectedRoutes()));
        routeButtons.Controls.Add(MakeButton("Remove", (_, _) => RemoveSelectedRoutes()));

        var routesGroup = Theme.Section("Routes");
        routesGroup.Controls.Add(_routes);
        routesGroup.Controls.Add(routeButtons);
        _routes.BringToFront();

        var topSplit = DarkSplit(Orientation.Vertical);
        topSplit.Panel1.Controls.Add(matrixGroup);
        topSplit.Panel2.Controls.Add(routesGroup);

        // --- monitor
        _monitor.Dock = DockStyle.Fill;
        _monitor.Font = new Font("Consolas", 9f);
        _monitor.BackColor = Theme.Surface;
        _monitor.ForeColor = Color.FromArgb(200, 206, 220);
        _monitor.BorderStyle = BorderStyle.None;
        _monitor.IntegralHeight = false;
        _monitor.HorizontalScrollbar = true;
        _monitor.SelectionMode = SelectionMode.MultiExtended;
        _monitor.KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.C) CopyMonitorSelection();
        };
        _monitorPause.CheckedChanged += (_, _) => _engine.MonitorEnabled = !_monitorPause.Checked;
        _monitorHideClock.CheckedChanged += (_, _) =>
        {
            _engine.Config.HideClockInMonitor = _monitorHideClock.Checked;
            MarkDirty();
        };

        var monitorBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false };
        monitorBar.Controls.Add(_monitorPause);
        monitorBar.Controls.Add(_monitorHideClock);
        monitorBar.Controls.Add(_monitorOutgoing);
        _monitorOutgoing.CheckedChanged += (_, _) => _engine.MonitorOutgoing = _monitorOutgoing.Checked;
        monitorBar.Controls.Add(MakeButton("Clear", (_, _) => _monitor.Items.Clear()));
        monitorBar.Controls.Add(MakeButton("Copy", (_, _) => CopyMonitorSelection(all: true)));

        foreach (Control c in monitorBar.Controls)
            if (c is CheckBox cb) { cb.ForeColor = Theme.Text; cb.FlatStyle = FlatStyle.Flat; cb.Padding = new Padding(0, 4, 8, 0); }
        var monitorGroup = Theme.Section("MIDI monitor  ·  IN = played on a device, OUT = sent to a device");
        monitorGroup.Controls.Add(_monitor);
        monitorGroup.Controls.Add(monitorBar);
        _monitor.BringToFront();

        // --- patch board: device list on the left, canvas on the right
        var paletteGroup = Theme.Section("Devices");
        paletteGroup.Controls.Add(_devices);
        paletteGroup.Controls.Add(new Label
        {
            Text = "Drag a device onto the board (IN / OUT chips: one port).\nRight-click: colour, icon, nickname.",
            Dock = DockStyle.Bottom,
            AutoSize = false,
            Height = 46,
            ForeColor = Theme.SubText,
            Padding = new Padding(2, 6, 2, 0),
        });
        _devices.BringToFront();

        var boardSplit = DarkSplit(Orientation.Vertical);
        boardSplit.FixedPanel = FixedPanel.Panel1;
        boardSplit.Panel1.Controls.Add(paletteGroup);
        var zoomLabel = new Label { AutoSize = true, Padding = new Padding(6, 7, 6, 0), Text = "100%", ForeColor = Theme.Text };
        var zoomBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(6, 4, 6, 4), BackColor = Theme.Background };
        zoomBar.Controls.Add(MakeButton("Fit all", (_, _) => _canvas.FitAll()));
        zoomBar.Controls.Add(MakeButton("−", (_, _) => _canvas.SetZoom(_canvas.Zoom / 1.2f)));
        zoomBar.Controls.Add(MakeButton("+", (_, _) => _canvas.SetZoom(_canvas.Zoom * 1.2f)));
        zoomBar.Controls.Add(MakeButton("100%", (_, _) => _canvas.SetZoom(1f)));
        zoomBar.Controls.Add(zoomLabel);
        zoomBar.Controls.Add(new Label
        {
            AutoSize = true,
            Padding = new Padding(12, 7, 0, 0),
            ForeColor = Theme.SubText,
            Text = "Mouse wheel zooms · drag empty space to pan",
        });
        foreach (Control c in zoomBar.Controls) if (c is Button b) b.MinimumSize = new Size(44, 0);
        _canvas.ZoomChanged += () => zoomLabel.Text = $"{_canvas.Zoom * 100:0}%";
        boardSplit.Panel2.Controls.Add(_canvas);
        boardSplit.Panel2.Controls.Add(zoomBar);

        var views = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background };
        views.Controls.Add(boardSplit);
        views.Controls.Add(topSplit);
        topSplit.Visible = false;
        void ShowView(bool board)
        {
            boardSplit.Visible = board;
            topSplit.Visible = !board;
            boardView.Checked = board;
            matrixView.Checked = !board;
        }
        boardView.Click += (_, _) => ShowView(true);
        matrixView.Click += (_, _) => ShowView(false);

        var mainSplit = DarkSplit(Orientation.Horizontal);
        mainSplit.Panel1.Controls.Add(views);
        mainSplit.Panel2.Controls.Add(monitorGroup);

        var statusStrip = new StatusStrip { SizingGrip = false };
        _status.ForeColor = Theme.SubText;
        _counts.ForeColor = Theme.SubText;
        statusStrip.Items.Add(_status);
        statusStrip.Items.Add(_counts);

        Controls.Add(mainSplit);
        Controls.Add(toolbar);
        Controls.Add(statusStrip);
        mainSplit.BringToFront();
        MainMenuStrip?.SendToBack(); // menu bar above the toolbar

        Shown += (_, _) =>
        {
            // Splitter positions can only be set once the controls have their real size.
            static void SetSplit(SplitContainer split, int distance)
            {
                try
                {
                    int max = (split.Orientation == Orientation.Vertical ? split.Width : split.Height) - split.Panel2MinSize - 1;
                    if (max > split.Panel1MinSize) split.SplitterDistance = Math.Clamp(distance, split.Panel1MinSize, max);
                }
                catch (InvalidOperationException) { }
            }
            SetSplit(mainSplit, (int)(mainSplit.Height * 0.68));
            SetSplit(boardSplit, (int)(300 * DeviceDpi / 96f));
            SetSplit(topSplit, (int)(topSplit.Width * 0.52));
        };
    }

    private static Button MakeButton(string text, EventHandler onClick)
    {
        var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(80, 0) };
        Theme.StyleButton(b);
        b.Click += onClick;
        return b;
    }

    /// <summary>A split container whose splitter is a thin dark line.</summary>
    private static SplitContainer DarkSplit(Orientation orientation)
    {
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = orientation, BackColor = Theme.Border, SplitterWidth = 3 };
        split.Panel1.BackColor = Theme.Background;
        split.Panel2.BackColor = Theme.Background;
        return split;
    }

    private void BuildTray()
    {
        _tray.Icon = Icon;
        _tray.Text = "MIDI Hub";
        var menu = new ContextMenuStrip();
        menu.Items.Add("Show MIDI Hub", null, (_, _) => ShowFromTray());
        menu.Items.Add("Panic (all notes off)", null, (_, _) => DoPanic());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApp());
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => ShowFromTray();
        _tray.Visible = true;
    }

    // ---------------------------------------------------------------- lifecycle

    private void OnLoaded()
    {
        _openAllInputsItem.Checked = _engine.Config.OpenAllInputs;
        _trayItem.Checked = _engine.Config.MinimizeToTray;
        _startMinItem.Checked = _engine.Config.StartMinimized;
        _startupItem.Checked = StartupRegistration.IsEnabled();
        _monitorHideClock.Checked = _engine.Config.HideClockInMonitor;

        _engine.RefreshDevices();
        _engine.Apply();
        _lastDeviceCounts = (Midi.WinMM.midiInGetNumDevs(), Midi.WinMM.midiOutGetNumDevs());
        foreach (var k in CurrentDeviceKeys()) _knownDevices.Add(k);
        RefreshAll();
        ReportDeviceErrors();

        _uiTimer.Start();
        _devicePoll.Start();

        if (_startMinimized || _engine.Config.StartMinimized)
        {
            if (_engine.Config.MinimizeToTray) BeginInvoke(HideToTray);
            else WindowState = FormWindowState.Minimized;
        }
    }

    private void OnClosing(object? sender, FormClosingEventArgs e)
    {
        _exiting = true;
        _uiTimer.Stop();
        _devicePoll.Stop();
        _deviceDebounce.Stop();
        SaveConfig();
        _tray.Visible = false;
        _engine.Dispose();
    }

    private void ExitApp()
    {
        _exiting = true;
        Close();
    }

    private void HideToTray()
    {
        Hide();
        _tray.ShowBalloonTip(2000, "MIDI Hub", "Still routing MIDI. Double-click this icon to open.", ToolTipIcon.Info);
    }

    private void ShowFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override void WndProc(ref Message m)
    {
        // Sent to every top-level window when hardware is plugged in or removed.
        if (m.Msg == WM_DEVICECHANGE && !_exiting)
        {
            _deviceDebounce.Stop();
            _deviceDebounce.Start();
        }
        base.WndProc(ref m);
    }

    // ---------------------------------------------------------------- devices

    private void PollDeviceCounts()
    {
        var counts = (Midi.WinMM.midiInGetNumDevs(), Midi.WinMM.midiOutGetNumDevs());
        if (counts != _lastDeviceCounts) CheckDevices();
    }

    private Flow8Form? _flow8;

    /// <summary>Shows the FLOW 8 remote-control window (one at a time).</summary>
    private void OpenFlow8(string? output)
    {
        if (_flow8 == null || _flow8.IsDisposed)
        {
            if (output != null) _engine.Config.Flow8Output = output;
            _flow8 = new Flow8Form(_engine, MarkDirty);
            _flow8.FormClosed += (_, _) => { _flow8 = null; SaveConfig(); };
            _flow8.Show(this);
        }
        else
        {
            if (_flow8.WindowState == FormWindowState.Minimized) _flow8.WindowState = FormWindowState.Normal;
            _flow8.Activate();
        }
    }

    private void CheckDevices(bool force = false)
    {
        _lastDeviceCounts = (Midi.WinMM.midiInGetNumDevs(), Midi.WinMM.midiOutGetNumDevs());
        bool changed = _engine.RefreshDevices();
        if (force && !changed) _engine.Apply();
        if (changed || force)
        {
            var added = CurrentDeviceKeys().Where(k => _knownDevices.Add(k)).ToList();
            foreach (var k in added) _newDevices.Add(k);

            RefreshAll();
            _flow8?.DevicesChanged();
            SetStatus(changed ? "MIDI devices changed — reconnected routes." : "Devices rescanned.");
            ReportDeviceErrors();

            var addedOffBoard = added.Where(k => !_engine.Config.Board.ContainsKey(k)).ToList();
            if (addedOffBoard.Count > 0)
            {
                var names = string.Join(", ", addedOffBoard.Select(k => _engine.Config.NameOf(k)).Distinct());
                SetStatus($"New MIDI device detected: {names} — drag it from \"Available devices\" onto the board.");
                _tray.ShowBalloonTip(3000, "New MIDI device", names, ToolTipIcon.Info);
            }
        }
    }

    private void ReportDeviceErrors()
    {
        var problems = _engine.AllInputNames().Select(_engine.InputStatus)
            .Concat(_engine.AllOutputNames().Select(_engine.OutputStatus))
            .Where(s => s.State == DeviceState.Error)
            .ToList();
        if (problems.Count > 0)
        {
            SetStatus($"Could not open {string.Join(", ", problems.Select(p => p.IsInput ? _engine.Config.InputName(p.Name) : _engine.Config.OutputName(p.Name)))} — " +
                      "is another program (a DAW?) using it? Close it, then press F5.");
        }
    }

    private void ApplyAndRefresh()
    {
        _engine.Apply();
        RefreshAll();
        ReportDeviceErrors();
        MarkDirty();
    }

    // ---------------------------------------------------------------- matrix

    private IEnumerable<string> CurrentDeviceKeys() =>
        _engine.AvailableInputs.Select(d => BoardKeys.Input(d.Name))
            .Concat(_engine.AvailableOutputs.Select(d => BoardKeys.Output(d.Name)));

    private void PopulatePalette() => _devices.Rebuild();

    /// <param name="styleKey">Device name, or a board key for an ambiguously named port (see DeviceStyles.KeyFor).</param>
    private void EditStyle(string styleKey)
    {
        using var dlg = new DeviceStyleDialog(_engine.Config, styleKey);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        DeviceStyles.Set(_engine.Config, styleKey, dlg.ChosenColor, dlg.ChosenIcon);
        RefreshAll();
        MarkDirty();
    }

    private void RefreshAll()
    {
        _canvas.Rebuild();
        PopulatePalette();
        RebuildMatrix();
        PopulateRoutes();
        UpdateCounts();
    }

    private void RebuildMatrix()
    {
        _matrixInputs = _engine.AllInputNames();
        _matrixOutputs = _engine.AllOutputNames();
        _headerColors.Clear();

        _matrix.SuspendLayout();
        _matrix.Rows.Clear();
        _matrix.Columns.Clear();

        using (var g = _matrix.CreateGraphics())
        {
            int widest = 120;
            foreach (var input in _matrixInputs)
                widest = Math.Max(widest, (int)g.MeasureString(_engine.Config.InputName(input) + "  (offline)", _matrix.Font).Width + 36);
            _matrix.RowHeadersWidth = Math.Min(widest, 320);
        }

        foreach (var output in _matrixOutputs)
        {
            var status = _engine.OutputStatus(output);
            var column = new DataGridViewCheckBoxColumn
            {
                HeaderText = _engine.Config.OutputName(output) + StatusSuffix(status),
                ThreeState = true,
                Width = 110,
                SortMode = DataGridViewColumnSortMode.NotSortable,
                Resizable = DataGridViewTriState.True,
                Tag = output,
            };
            column.HeaderCell.ToolTipText = DeviceTooltip(status, "Output");
            _matrix.Columns.Add(column);
        }

        if (_matrixOutputs.Count == 0)
        {
            _matrix.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "No MIDI outputs found",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            });
        }

        foreach (var input in _matrixInputs)
        {
            int index = _matrix.Rows.Add();
            var row = _matrix.Rows[index];
            var status = _engine.InputStatus(input);
            row.HeaderCell.Value = _engine.Config.InputName(input) + StatusSuffix(status);
            row.HeaderCell.ToolTipText = DeviceTooltip(status, "Input");
            row.Tag = input;
            if (_matrixOutputs.Count > 0) UpdateMatrixRow(index);
        }

        _matrix.ResumeLayout();
        _matrix.ClearSelection();
    }

    private static string StatusSuffix(DeviceStatus s) => s.State switch
    {
        DeviceState.Offline => "  (offline)",
        DeviceState.Error => "  (busy)",
        _ => "",
    };

    private string DeviceTooltip(DeviceStatus s, string kind)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{kind}: {s.Name}");
        if (_engine.Config.AliasOf(s.IsInput ? BoardKeys.Input(s.Name) : BoardKeys.Output(s.Name)) is { } alias)
            sb.AppendLine($"Nickname: {alias}");
        sb.Append(s.State switch
        {
            DeviceState.Open => "Connected and open.",
            DeviceState.Idle => "Connected (not opened — no route uses it).",
            DeviceState.Offline => "Not plugged in. Routes come back automatically when it is.",
            DeviceState.Error => $"Could not open: {s.Error}\nAnother program may be using it.",
            _ => "",
        });
        sb.Append("\nRight-click to rename.");
        return sb.ToString();
    }

    private void UpdateMatrixRow(int rowIndex)
    {
        var input = _matrixInputs[rowIndex];
        var row = _matrix.Rows[rowIndex];
        for (int c = 0; c < _matrixOutputs.Count; c++)
        {
            var output = _matrixOutputs[c];
            var routes = _engine.Config.Routes.Where(r => r.Input == input && r.Output == output).ToList();
            var cell = row.Cells[c];

            cell.Value = routes.Count == 0 ? CheckState.Unchecked
                : routes.Any(r => r.Enabled) ? CheckState.Checked
                : CheckState.Indeterminate;

            bool custom = routes.Any(r => r.Enabled && !r.IsPlain);
            cell.Style.BackColor = custom ? CustomRouteColor : Color.Empty;
            cell.Style.SelectionBackColor = custom ? CustomRouteColor : _matrix.DefaultCellStyle.BackColor;

            cell.ToolTipText = routes.Count == 0
                ? $"{_engine.Config.InputName(input)} → {_engine.Config.OutputName(output)}\nClick to connect."
                : string.Join("\n", routes.Select(r =>
                      (r.Enabled ? "● " : "○ (off) ") + (r.Name.Length > 0 ? r.Name + ": " : "") + r.Describe()))
                  + "\nClick to switch on/off, right-click for settings.";
        }
    }

    private void MatrixCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        // Draw a small activity dot in the corner of a header while MIDI flows through that device.
        if (e.Graphics == null) return;
        bool isRowHeader = e.ColumnIndex == -1 && e.RowIndex >= 0;
        bool isColumnHeader = e.RowIndex == -1 && e.ColumnIndex >= 0 && e.ColumnIndex < _matrixOutputs.Count;
        if (!isRowHeader && !isColumnHeader) return;

        e.Paint(e.CellBounds, DataGridViewPaintParts.All);
        string key = isRowHeader ? "in:" + _matrixInputs[e.RowIndex] : "out:" + _matrixOutputs[e.ColumnIndex];
        bool active = _headerColors.TryGetValue(key, out var color) && color == ActivityColor;
        int size = 9;
        var dot = isRowHeader
            ? new Rectangle(e.CellBounds.Left + 6, e.CellBounds.Top + (e.CellBounds.Height - size) / 2, size, size)
            : new Rectangle(e.CellBounds.Left + 5, e.CellBounds.Top + 5, size, size);
        using var brush = new SolidBrush(active ? Theme.Activity : Theme.Offline);
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        e.Graphics.FillEllipse(brush, dot);
        e.Handled = true;
    }

    private void MatrixMouseClick(object? sender, DataGridViewCellMouseEventArgs e)
    {
        // Column header: an output
        if (e.RowIndex == -1 && e.ColumnIndex >= 0 && e.ColumnIndex < _matrixOutputs.Count)
        {
            if (e.Button == MouseButtons.Right) ShowDeviceMenu(_matrixOutputs[e.ColumnIndex], false);
            return;
        }
        // Row header: an input
        if (e.ColumnIndex == -1 && e.RowIndex >= 0)
        {
            if (e.Button == MouseButtons.Right) ShowDeviceMenu(_matrixInputs[e.RowIndex], true);
            return;
        }
        if (e.RowIndex < 0 || e.ColumnIndex < 0 || e.ColumnIndex >= _matrixOutputs.Count) return;

        var input = _matrixInputs[e.RowIndex];
        var output = _matrixOutputs[e.ColumnIndex];

        if (e.Button == MouseButtons.Left) ToggleConnection(input, output);
        else if (e.Button == MouseButtons.Right) ShowCellMenu(input, output);
    }

    private void ToggleConnection(string input, string output)
    {
        var routes = _engine.Config.Routes.Where(r => r.Input == input && r.Output == output).ToList();
        if (routes.Count == 0)
        {
            _engine.Config.Routes.Add(new Route { Input = input, Output = output });
        }
        else if (routes.All(r => !r.Enabled))
        {
            routes.ForEach(r => r.Enabled = true);
        }
        else
        {
            // Plain connections are removed; ones with custom settings are just switched off so the settings survive.
            foreach (var r in routes)
            {
                if (r.IsPlain) _engine.Config.Routes.Remove(r);
                else r.Enabled = false;
            }
        }
        ApplyAndRefresh();
    }

    private void ShowCellMenu(string input, string output)
    {
        var routes = _engine.Config.Routes.Where(r => r.Input == input && r.Output == output).ToList();
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripLabel($"{_engine.Config.InputName(input)} → {_engine.Config.OutputName(output)}")
        {
            Font = new Font(Font, FontStyle.Bold),
        });
        menu.Items.Add(new ToolStripSeparator());

        foreach (var r in routes)
        {
            var route = r;
            var label = (r.Name.Length > 0 ? r.Name + ": " : "") + r.Describe() + (r.Enabled ? "" : "  (off)");
            menu.Items.Add("Edit  " + label + "…", null, (_, _) => EditRoute(route));
        }
        if (routes.Count == 0)
            menu.Items.Add("Connect with settings…", null, (_, _) => AddRoute(input, output));
        else
            menu.Items.Add("Add another route (e.g. a second split zone)…", null, (_, _) => AddRoute(input, output));

        if (routes.Count > 0)
        {
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Remove", null, (_, _) =>
            {
                routes.ForEach(r => _engine.Config.Routes.Remove(r));
                ApplyAndRefresh();
            });
        }
        menu.Show(Cursor.Position);
    }

    private void ShowDeviceMenu(string device, bool isInput)
    {
        var status = isInput ? _engine.InputStatus(device) : _engine.OutputStatus(device);
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripLabel(device) { Font = new Font(Font, FontStyle.Bold) });
        menu.Items.Add(new ToolStripSeparator());
        var key = isInput ? BoardKeys.Input(device) : BoardKeys.Output(device);
        menu.Items.Add("Rename (nickname)…", null, (_, _) => RenameDevice(key));
        if (_engine.Config.Aliases.ContainsKey(key))
            menu.Items.Add("Clear nickname", null, (_, _) =>
            {
                _engine.Config.Aliases.Remove(key);
                RefreshAll();
                MarkDirty();
            });

        var related = _engine.Config.Routes.Where(r => isInput ? r.Input == device : r.Output == device).ToList();
        if (related.Count > 0)
        {
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add($"Remove all {related.Count} route(s) {(isInput ? "from" : "to")} this device", null, (_, _) =>
            {
                related.ForEach(r => _engine.Config.Routes.Remove(r));
                ApplyAndRefresh();
            });
        }
        if (status.State == DeviceState.Offline && related.Count == 0)
        {
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("(not connected)").Enabled = false;
        }
        menu.Show(Cursor.Position);
    }

    /// <param name="key">Board key: nicknames for a device's input and output port are separate.</param>
    private void RenameDevice(string key)
    {
        var device = BoardKeys.Device(key);
        var kind = BoardKeys.IsInput(key) ? "input" : "output";
        _engine.Config.Aliases.TryGetValue(key, out var current);
        var name = InputDialog.Show(this, "Nickname",
            $"Nickname for the {kind} port \"{device}\"\n(e.g. \"Casio\", \"Lower keyboard\").\n\n" +
            (BoardKeys.IsInput(key)
                ? "Tip: play the keyboard first — the block of the port it uses flashes green."
                : "Tip: right-click → Send test note first, to hear which instrument this port reaches."),
            current ?? "");
        if (name == null) return;
        if (string.IsNullOrWhiteSpace(name)) _engine.Config.Aliases.Remove(key);
        else _engine.Config.Aliases[key] = name.Trim();
        RefreshAll();
        MarkDirty();
    }

    // ---------------------------------------------------------------- route list

    private void PopulateRoutes()
    {
        _populatingRoutes = true;
        var selected = _routes.SelectedItems.Cast<ListViewItem>().Select(i => (Route)i.Tag!).ToHashSet();
        _routes.BeginUpdate();
        _routes.Items.Clear();
        foreach (var r in _engine.Config.Routes)
        {
            var item = new ListViewItem("")
            {
                Checked = r.Enabled,
                Tag = r,
            };
            item.SubItems.Add(_engine.Config.InputName(r.Input));
            item.SubItems.Add(_engine.Config.OutputName(r.Output));
            item.SubItems.Add(r.Describe());
            item.SubItems.Add(r.Name);

            bool active = _engine.IsRouteActive(r.Id);
            if (!r.Enabled) item.ForeColor = Theme.SubText;
            else if (!active)
            {
                item.ForeColor = Theme.Error;
                item.ToolTipText = "A device in this route is not connected or could not be opened.";
            }
            item.Selected = selected.Contains(r);
            _routes.Items.Add(item);
        }
        _routes.EndUpdate();
        _routes.ShowItemToolTips = true;
        _populatingRoutes = false;
    }

    private void RouteChecked(object? sender, ItemCheckedEventArgs e)
    {
        if (_populatingRoutes || e.Item.Tag is not Route r) return;
        if (r.Enabled == e.Item.Checked) return;
        r.Enabled = e.Item.Checked;
        // Rebuilding the list from inside ItemChecked confuses the ListView; do it right after.
        BeginInvoke(ApplyAndRefresh);
    }

    private List<Route> SelectedRoutes() => _routes.SelectedItems.Cast<ListViewItem>().Select(i => (Route)i.Tag!).ToList();

    private void AddRoute(string? input, string? output)
    {
        var inputs = _engine.AllInputNames();
        var outputs = _engine.AllOutputNames();
        if (inputs.Count == 0 || outputs.Count == 0)
        {
            MessageBox.Show(this, "Plug in at least one MIDI input and one MIDI output first (then press F5).",
                "Add route", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var route = new Route { Input = input ?? inputs[0], Output = output ?? outputs[0] };
        using var dlg = new RouteEditorForm(_engine, route, isNew: true);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _engine.Config.Routes.Add(route);
        ApplyAndRefresh();
    }

    private void EditRoute(Route route)
    {
        var copy = route.Clone();
        using var dlg = new RouteEditorForm(_engine, copy, isNew: false);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        route.CopySettingsFrom(copy); // edit in place so notes held through this route are released correctly
        ApplyAndRefresh();
    }

    private void EditSelectedRoute()
    {
        var route = SelectedRoutes().FirstOrDefault();
        if (route != null) EditRoute(route);
    }

    private void DuplicateSelectedRoutes()
    {
        foreach (var r in SelectedRoutes())
        {
            var copy = r.Clone();
            _engine.Config.Routes.Insert(_engine.Config.Routes.IndexOf(r) + 1, copy);
        }
        ApplyAndRefresh();
    }

    private void RemoveSelectedRoutes()
    {
        var selected = SelectedRoutes();
        if (selected.Count == 0) return;
        foreach (var r in selected) _engine.Config.Routes.Remove(r);
        ApplyAndRefresh();
    }

    private void ConnectAll()
    {
        foreach (var input in _engine.AvailableInputs)
        foreach (var output in _engine.AvailableOutputs)
        {
            if (!_engine.Config.Routes.Any(r => r.Input == input.Name && r.Output == output.Name))
                _engine.Config.Routes.Add(new Route { Input = input.Name, Output = output.Name });
        }
        ApplyAndRefresh();
    }

    private void RemoveAllRoutes()
    {
        if (_engine.Config.Routes.Count == 0) return;
        if (MessageBox.Show(this, $"Remove all {_engine.Config.Routes.Count} routes?", "Remove all routes",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        _engine.Config.Routes.Clear();
        ApplyAndRefresh();
    }

    // ---------------------------------------------------------------- monitor & activity

    private void UiTick()
    {
        if (!Visible)
        {
            // Nothing to draw while hidden in the tray; just keep the queue from filling up.
            foreach (var _ in _engine.DrainMonitor()) { }
            return;
        }

        UpdateActivityLights();
        _canvas.Tick();
        _devices.Tick();
        DrainMonitor();
    }

    private void UpdateActivityLights()
    {
        long now = Environment.TickCount64;
        for (int i = 0; i < _matrixInputs.Count && i < _matrix.Rows.Count; i++)
        {
            var name = _matrixInputs[i];
            var color = HeaderColor(_engine.InputStatus(name).State, now - _engine.InputActivity(name));
            if (SetHeaderColor("in:" + name, color))
            {
                _matrix.Rows[i].HeaderCell.Style.BackColor = color == ActivityColor ? Theme.Surface2 : color;
                _matrix.InvalidateCell(-1, i);
            }
        }
        for (int i = 0; i < _matrixOutputs.Count && i < _matrix.Columns.Count; i++)
        {
            var name = _matrixOutputs[i];
            var color = HeaderColor(_engine.OutputStatus(name).State, now - _engine.OutputActivity(name));
            if (SetHeaderColor("out:" + name, color))
            {
                _matrix.Columns[i].HeaderCell.Style.BackColor = color == ActivityColor ? Theme.Surface2 : color;
                _matrix.InvalidateCell(i, -1);
            }
        }
    }

    private static Color HeaderColor(DeviceState state, long sinceActivity) => state switch
    {
        DeviceState.Offline => OfflineColor,
        DeviceState.Error => ErrorColor,
        DeviceState.Open when sinceActivity < ActivityFlashMs => ActivityColor,
        _ => Theme.Surface2,
    };

    private bool SetHeaderColor(string key, Color color)
    {
        if (_headerColors.TryGetValue(key, out var old) && old == color) return false;
        _headerColors[key] = color;
        return true;
    }

    private void DrainMonitor()
    {
        var lines = new List<string>();
        bool hideClock = _engine.Config.HideClockInMonitor;
        foreach (var e in _engine.DrainMonitor())
        {
            if (hideClock && e.SysEx == null && MidiText.IsClockOrSensing(e.Message)) continue;
            lines.Add(FormatEvent(e));
        }
        if (lines.Count == 0) return;
        if (lines.Count > MonitorMaxLines) lines = lines.Skip(lines.Count - MonitorMaxLines).ToList();

        bool atBottom = _monitor.Items.Count == 0 ||
                        _monitor.TopIndex >= _monitor.Items.Count - Math.Max(1, _monitor.ClientSize.Height / Math.Max(1, _monitor.ItemHeight)) - 1;

        _monitor.BeginUpdate();
        int overflow = _monitor.Items.Count + lines.Count - MonitorMaxLines;
        for (int i = 0; i < overflow && _monitor.Items.Count > 0; i++) _monitor.Items.RemoveAt(0);
        foreach (var line in lines) _monitor.Items.Add(line);
        if (atBottom) _monitor.TopIndex = Math.Max(0, _monitor.Items.Count - 1);
        _monitor.EndUpdate();
    }

    private string FormatEvent(MonitorEvent e)
    {
        // Always show the real Windows port name, so two ports of one keyboard can't be confused.
        var device = e.Device;
        if (_engine.Config.AliasOf(e.Outgoing ? BoardKeys.Output(e.Device) : BoardKeys.Input(e.Device)) is { } alias)
            device = $"{alias} [{e.Device}]";
        string hex, text;
        if (e.SysEx != null)
        {
            hex = "F0 …";
            text = MidiText.DescribeSysEx(e.SysEx);
        }
        else
        {
            hex = MidiText.Hex(e.Message);
            text = MidiText.Describe(e.Message);
        }
        string routed;
        if (e.Outgoing) routed = "";
        else if (e.RoutedTo > 0) routed = $"→ sent to {e.RoutedTo}";
        else if (e.Wires > 0) routed = "→ blocked by the wire's settings (channel / key range / message filter)";
        else if (!_engine.Config.Board.ContainsKey(BoardKeys.Input(e.Device)))
            routed = "→ not routed: this port is NOT on the board (find it in Available devices)";
        else routed = "→ not routed: no working wire from this port";
        var direction = e.Outgoing ? "OUT" : "IN ";
        return $"{e.Time:HH:mm:ss.fff}  {direction} {device,-34}  {hex,-9} {text,-52} {routed}";
    }

    private void CopyMonitorSelection(bool all = false)
    {
        var items = all || _monitor.SelectedItems.Count == 0 ? _monitor.Items.Cast<string>() : _monitor.SelectedItems.Cast<string>();
        var text = string.Join(Environment.NewLine, items);
        if (text.Length > 0) Clipboard.SetText(text);
    }

    // ---------------------------------------------------------------- misc

    private void SendTestNote(string output, int channel)
    {
        var error = _engine.SendTestNote(output, channel);
        SetStatus(error == null
            ? $"Test note (middle C, channel {channel}) sent to {_engine.Config.OutputName(output)}. " +
              "No sound? Try another channel, or the device's other MIDI port if it has several."
            : $"Could not send to {_engine.Config.OutputName(output)}: {error}");
        RefreshAll();
    }

    private void DoPanic()
    {
        _engine.Panic();
        SetStatus("Panic sent: all notes off, all sound off and sustain off on every channel of every output.");
    }

    private void UpdateCounts()
    {
        int total = _engine.Config.Routes.Count;
        _counts.Text = $"Inputs: {_engine.AvailableInputs.Count}   Outputs: {_engine.AvailableOutputs.Count}   " +
                       $"Active routes: {_engine.ActiveRouteCount}/{total}";
        _tray.Text = Truncate($"MIDI Hub — {_engine.ActiveRouteCount} active route(s)", 63);
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    private void SetStatus(string text) => _status.Text = text;

    private void MarkDirty()
    {
        UpdateCounts();
        _saveDebounce.Stop();
        _saveDebounce.Start();
    }

    private void SaveConfig()
    {
        try
        {
            _engine.Config.Save(_configPath);
        }
        catch (Exception ex)
        {
            SetStatus("Could not save settings: " + ex.Message);
        }
    }

    private void SavePreset()
    {
        using var dlg = new SaveFileDialog
        {
            Filter = "MIDI Hub preset (*.midihub.json)|*.midihub.json|JSON (*.json)|*.json",
            FileName = "My setup.midihub.json",
            InitialDirectory = PresetsFolder(),
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            _engine.Config.Save(dlg.FileName);
            SetStatus("Preset saved: " + Path.GetFileName(dlg.FileName));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Save preset", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void LoadPreset()
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "MIDI Hub preset (*.midihub.json;*.json)|*.midihub.json;*.json|All files (*.*)|*.*",
            InitialDirectory = PresetsFolder(),
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var preset = HubConfig.Load(dlg.FileName);
            // A preset brings routes and nicknames; the app options stay as they are.
            _engine.Config.Routes = preset.Routes;
            _engine.Config.Aliases = preset.Aliases;
            _engine.Config.Board = preset.Board;
            if (preset.Styles.Count > 0) _engine.Config.Styles = preset.Styles;
            ApplyAndRefresh();
            SetStatus("Preset loaded: " + Path.GetFileName(dlg.FileName));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "That file could not be read as a MIDI Hub preset.\n\n" + ex.Message,
                "Open preset", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private string PresetsFolder()
    {
        var dir = Path.Combine(Path.GetDirectoryName(_configPath)!, "Presets");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private void OpenSettingsFolder()
    {
        var dir = Path.GetDirectoryName(_configPath)!;
        Directory.CreateDirectory(dir);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }

    private void ShowHelp()
    {
        MessageBox.Show(this,
            "1. Plug in your USB-MIDI keyboards and USB-MIDI adapters. They appear automatically " +
            "(press F5 to rescan).\n\n" +
            "2. In the matrix, each row is an input (a keyboard) and each column is an output (a synth, " +
            "a sound module, an adapter's MIDI OUT). Click a box to connect them. Several inputs can feed one " +
            "output (merge) and one input can feed several outputs (thru/split).\n\n" +
            "3. Right-click a box for settings: input/output channel, keyboard split (lowest/highest key, with " +
            "Learn), transpose, velocity and which message types pass. Add a second route between the same " +
            "pair for a second split zone.\n\n" +
            "4. Right-click a device name to give it a nickname — handy when several adapters share a name.\n\n" +
            "5. Routes are saved automatically. Save presets for different setups (File menu).\n\n" +
            "Tips:\n" +
            "• Windows lets only one program open a MIDI port at a time. If a device shows \"busy\", close the " +
            "other program (or turn off \"Listen to all inputs\" so MIDI Hub only opens what it routes).\n" +
            "• To send the merged MIDI into a DAW on this PC, install a virtual MIDI cable (for example loopMIDI) " +
            "and route to it.\n" +
            "• PANIC (Ctrl+P) silences stuck notes on every output.\n\n" +
            "No sound?\n" +
            "• In the monitor, an IN line should say \"→ sent to 1\" and be followed by an OUT line. " +
            "\"→ not routed\" means there is no wire (or it is switched off, or its channel/split filters out the note).\n" +
            "• Right-click the receiving block → Send test note. No sound on channel 1? Try other channels: " +
            "the instrument may listen on another MIDI channel.\n" +
            "• Many USB keyboards appear as several ports (e.g. \"FM1\" and \"MIDIOUT2 (FM1)\"). " +
            "Usually only the first one plays the built-in sounds — try the other one.\n" +
            "• Check the instrument's own MIDI settings: MIDI receive on, USB MIDI selected as source, correct receive channel.\n" +
            "• A controller keyboard without built-in sounds can't make sound from MIDI; route it to a synth instead.",
            "How to use MIDI Hub", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
