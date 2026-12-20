using MidiHub.Core;

namespace MidiHub.UI;

/// <summary>
/// Modules: a sidebar with one button per switched-on module, each module's page shown in the main
/// window or popped out into its own window (so two screens can show two modules side by side).
/// </summary>
public sealed partial class MainForm
{
    private readonly Panel _nav = new() { Dock = DockStyle.Left, Width = 196, BackColor = Theme.Surface, Padding = new Padding(10, 12, 10, 12) };
    private readonly Panel _pageHost = new() { Dock = DockStyle.Fill, BackColor = Theme.Background };
    private readonly Dictionary<string, Control> _pages = new();
    private readonly Dictionary<string, ModuleWindow> _windows = new();
    private readonly Dictionary<string, (Panel Row, Button Open, Button PopOut)> _navRows = new();
    private readonly Panel _poppedOutNote = new() { Dock = DockStyle.Fill, BackColor = Theme.Background, Visible = false };
    private readonly Label _poppedOutText = new() { AutoSize = false, Dock = DockStyle.Top, Height = 70, TextAlign = ContentAlignment.BottomCenter, ForeColor = Theme.SubText };
    private readonly Panel _noModulesNote = new() { Dock = DockStyle.Fill, BackColor = Theme.Background, Visible = false };
    private string? _poppedOutShown;
    private Flow8Panel _flow8Panel = null!;
    private Rc5Panel _rc5Panel = null!;
    private ScenesPanel _scenesPanel = null!;
    private ClockPanel _clockPanel = null!;
    private CcMapPanel _ccMapPanel = null!;
    private readonly Dictionary<string, IModulePage> _modulePages = new();
    private bool _rc5HintShown;
    private ToolStripMenuItem _routesMenu = null!;
    private bool _flow8HintShown;

    /// <summary>Puts the module pages in place. <paramref name="midiPage"/> is the routing board, matrix and monitor.</summary>
    private void BuildModules(Control midiPage)
    {
        _flow8Panel = new Flow8Panel(_engine, MarkDirty) { Dock = DockStyle.Fill };
        _pages[HubModules.Midi] = midiPage;
        _pages[HubModules.Flow8] = _flow8Panel;
        _rc5Panel = new Rc5Panel(_engine, MarkDirty);
        _pages[HubModules.Rc5] = _rc5Panel;
        _modulePages[HubModules.Flow8] = _flow8Panel;
        _modulePages[HubModules.Rc5] = _rc5Panel;
        _clockPanel = new ClockPanel(_engine, MarkDirty);
        _pages[HubModules.Clock] = _clockPanel;
        _modulePages[HubModules.Clock] = _clockPanel;
        _ccMapPanel = new CcMapPanel(_engine, MarkDirty);
        _pages[HubModules.CcMap] = _ccMapPanel;
        _modulePages[HubModules.CcMap] = _ccMapPanel;
        _scenesPanel = new ScenesPanel(_engine, ApplyAndRefresh, LoadFlow8Snapshot, SelectRc5Memory, SetTempo);
        _pages[HubModules.Scenes] = _scenesPanel;
        _modulePages[HubModules.Scenes] = _scenesPanel;
        foreach (var page in _pages.Values)
        {
            page.Dock = DockStyle.Fill;
            page.Visible = false;
            _pageHost.Controls.Add(page);
        }

        // "This module is in its own window" placeholder
        var bringBack = MakeButton("Show it here again", (_, _) => { if (_poppedOutShown != null) DockModule(_poppedOutShown); });
        var focus = MakeButton("Go to its window", (_, _) => { if (_poppedOutShown != null) FocusWindow(_poppedOutShown); });
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(0, 10, 0, 0) };
        buttons.Controls.Add(focus);
        buttons.Controls.Add(bringBack);
        buttons.Resize += (_, _) => buttons.Padding = new Padding(Math.Max(0, (buttons.Width - 300) / 2), 10, 0, 0);
        _poppedOutNote.Controls.Add(buttons);
        _poppedOutNote.Controls.Add(_poppedOutText);
        _pageHost.Controls.Add(_poppedOutNote);

        var none = new Label
        {
            Dock = DockStyle.Top,
            Height = 70,
            TextAlign = ContentAlignment.BottomCenter,
            ForeColor = Theme.SubText,
            Text = "No module is switched on.",
        };
        var openSettings = MakeButton("Open Settings…", (_, _) => ShowSettings());
        var noneButtons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(0, 10, 0, 0) };
        noneButtons.Controls.Add(openSettings);
        noneButtons.Resize += (_, _) => noneButtons.Padding = new Padding(Math.Max(0, (noneButtons.Width - 140) / 2), 10, 0, 0);
        _noModulesNote.Controls.Add(noneButtons);
        _noModulesNote.Controls.Add(none);
        _pageHost.Controls.Add(_noModulesNote);

        BuildNav();
    }

    private void BuildNav()
    {
        var title = new Label
        {
            Text = "Music Hub",
            Dock = DockStyle.Top,
            Height = 40,
            Font = new Font(Font.FontFamily, Font.Size * 1.45f, FontStyle.Bold),
            ForeColor = Theme.Text,
        };
        var caption = new Label
        {
            Text = "MODULES",
            Dock = DockStyle.Top,
            Height = 22,
            Font = new Font(Font.FontFamily, 7.5f, FontStyle.Bold),
            ForeColor = Theme.SubText,
        };

        var list = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Surface };
        foreach (var module in HubModules.All)
        {
            var id = module.Id;
            var row = new Panel { Width = 176, Height = 38, Margin = new Padding(0, 0, 0, 4), BackColor = Theme.Surface };
            var open = new Button { Text = module.Name, Bounds = new Rectangle(0, 0, 140, 36), TextAlign = ContentAlignment.MiddleLeft };
            var popOut = new Button { Text = "⧉", Bounds = new Rectangle(142, 0, 34, 36) };
            Theme.StyleButton(open);
            Theme.StyleButton(popOut);
            popOut.Padding = Padding.Empty;
            open.Click += (_, _) => ShowModule(id);
            popOut.Click += (_, _) =>
            {
                if (_windows.ContainsKey(id)) DockModule(id);
                else PopOutModule(id);
            };
            row.Controls.Add(open);
            row.Controls.Add(popOut);
            list.Controls.Add(row);
            _navRows[id] = (row, open, popOut);
        }

        var settings = new Button { Text = "⚙  Settings", Dock = DockStyle.Bottom, Height = 36, TextAlign = ContentAlignment.MiddleLeft };
        Theme.StyleButton(settings);
        settings.Click += (_, _) => ShowSettings();

        _nav.Controls.Add(list);
        _nav.Controls.Add(settings);
        _nav.Controls.Add(caption);
        _nav.Controls.Add(title);
    }

    /// <summary>Applies the module switches: starts or stops each module, opens its saved window, fixes the sidebar.</summary>
    private void ApplyModules()
    {
        var config = _engine.Config;
        bool midiOn = config.IsModuleOn(HubModules.Midi);
        if (_engine.RoutingEnabled != midiOn)
        {
            _engine.RoutingEnabled = midiOn;
            _engine.Apply();
        }
        _rc5Panel.ClockModuleOn = config.IsModuleOn(HubModules.Clock);
        foreach (var (id, page) in _modulePages) page.SetActive(config.IsModuleOn(id));

        _routesMenu.Visible = midiOn;
        _openAllInputsItem.Visible = midiOn;

        foreach (var module in HubModules.All)
        {
            bool on = config.IsModuleOn(module.Id);
            var (row, _, popOut) = _navRows[module.Id];
            row.Visible = on;
            _toolTip.SetToolTip(popOut, _windows.ContainsKey(module.Id) ? "Show it in this window again" : "Open in its own window (e.g. on another screen)");

            if (!on && _windows.TryGetValue(module.Id, out var window)) CloseWindow(module.Id, window, keepPlacement: true);
            if (on && !_windows.ContainsKey(module.Id) && config.ModuleWindows.ContainsKey(module.Id)) PopOutModule(module.Id, activate: false);
        }

        var active = config.ActiveModule;
        if (active == null || !config.IsModuleOn(active) || _windows.ContainsKey(active))
            active = FirstDockedModule() ?? HubModules.All.FirstOrDefault(m => config.IsModuleOn(m.Id))?.Id;
        ShowModule(active);
        UpdateCounts();
    }

    /// <summary>Shows a module's page in the main window (or, if it has its own window, a note pointing to it).</summary>
    private void ShowModule(string? id)
    {
        if (id != null && !_engine.Config.IsModuleOn(id)) id = null;
        if (id != null && _engine.Config.ActiveModule != id)
        {
            _engine.Config.ActiveModule = id;
            MarkDirty();
        }

        bool poppedOut = id != null && _windows.ContainsKey(id);
        foreach (var (pageId, page) in _pages)
            if (page.Parent == _pageHost) page.Visible = pageId == id && !poppedOut;

        _poppedOutShown = poppedOut ? id : null;
        _poppedOutNote.Visible = poppedOut;
        if (poppedOut) _poppedOutText.Text = $"{HubModules.Find(id)!.Name} is open in its own window.";
        _noModulesNote.Visible = id == null;

        foreach (var (navId, (_, open, _)) in _navRows)
        {
            bool selected = navId == id;
            Theme.StyleButton(open, selected ? Theme.Accent : null);
            open.Font = new Font(Font, selected ? FontStyle.Bold : FontStyle.Regular);
        }
        if (poppedOut) FocusWindow(id!);
    }

    private void PopOutModule(string id, bool activate = true)
    {
        if (_windows.ContainsKey(id) || !_pages.TryGetValue(id, out var page)) return;
        var module = HubModules.Find(id)!;
        _pageHost.Controls.Remove(page);
        page.Visible = true;

        var window = new ModuleWindow($"{module.Name} — Music Hub", page);
        window.Place(_engine.Config.ModuleWindows.GetValueOrDefault(id), near: Bounds);
        window.PlacementChanged += p => { _engine.Config.ModuleWindows[id] = p; MarkDirty(); };
        window.FormClosing += (_, e) =>
        {
            if (_exiting || window.ClosingOnPurpose) return;
            // Closing the window puts the module back in the main window.
            e.Cancel = true;
            DockModule(id);
        };
        _windows[id] = window;
        _engine.Config.ModuleWindows[id] = window.Placement();
        MarkDirty();

        if (Visible) window.Show();
        if (activate) window.Activate();
        _toolTip.SetToolTip(_navRows[id].PopOut, "Show it in this window again");
        // Keep something useful in the main window: another module that is still in it, if any.
        if (_engine.Config.ActiveModule == id) ShowModule(FirstDockedModule() ?? id);
    }

    private string? FirstDockedModule() =>
        HubModules.All.FirstOrDefault(m => _engine.Config.IsModuleOn(m.Id) && !_windows.ContainsKey(m.Id))?.Id;

    /// <summary>Moves a popped-out module back into the main window.</summary>
    private void DockModule(string id)
    {
        if (_windows.TryGetValue(id, out var window)) CloseWindow(id, window, keepPlacement: false);
        _toolTip.SetToolTip(_navRows[id].PopOut, "Open in its own window (e.g. on another screen)");
        ShowModule(id);
        Activate();
    }

    private void CloseWindow(string id, ModuleWindow window, bool keepPlacement)
    {
        _windows.Remove(id);
        var page = _pages[id];
        window.Release(page);
        page.Visible = false;
        _pageHost.Controls.Add(page);
        window.ClosingOnPurpose = true;
        window.Close();
        window.Dispose();
        if (!keepPlacement)
        {
            _engine.Config.ModuleWindows.Remove(id);
            MarkDirty();
        }
    }

    private void FocusWindow(string id)
    {
        if (!_windows.TryGetValue(id, out var window)) return;
        if (!window.Visible) window.Show();
        if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
        window.Activate();
    }

    private void SetModuleWindowsVisible(bool visible)
    {
        foreach (var window in _windows.Values)
        {
            if (visible) window.Show();
            else window.Hide();
        }
    }

    private void CloseAllModuleWindows()
    {
        foreach (var window in _windows.Values.ToList())
        {
            window.ClosingOnPurpose = true;
            window.Close();
        }
    }

    /// <summary>Right-click "Open FLOW 8 mixer…" on the board, or the Devices menu.</summary>
    private void OpenFlow8(string? output)
    {
        if (!_engine.Config.IsModuleOn(HubModules.Flow8))
        {
            if (MessageBox.Show(this, "The Behringer FLOW 8 module is switched off. Switch it on?\n\n(You can change this later in Settings.)",
                    "Music Hub", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            _engine.Config.SetModule(HubModules.Flow8, true);
            MarkDirty();
            ApplyModules();
        }
        if (output != null) _flow8Panel.UseOutput(output);
        ShowModule(HubModules.Flow8);
    }

    /// <summary>When a FLOW 8 is plugged in but its module is off, say once how to turn it on.</summary>
    private void SuggestModulesForDevices()
    {
        SuggestRc5Module();
        if (_flow8HintShown || _engine.Config.IsModuleOn(HubModules.Flow8) || !_flow8Panel.Flow8Connected) return;
        _flow8HintShown = true;
        SetStatus("A Behringer FLOW 8 is connected: switch on the FLOW 8 module in Settings to control it from here.");
    }

    /// <summary>For scenes: load a FLOW 8 snapshot through its page, or straight to its last port if that module is off.</summary>
    private string? LoadFlow8Snapshot(int number)
    {
        if (_engine.Config.IsModuleOn(HubModules.Flow8)) return _flow8Panel.LoadSnapshot(number);
        var output = _engine.Config.Flow8Output ?? _engine.AvailableOutputs.Select(d => d.Name).FirstOrDefault(Flow8.IsFlow8);
        return output == null ? "no FLOW 8 found" : _engine.Send(output, Flow8.Snapshot(number));
    }

    /// <summary>For scenes: set the MIDI clock's tempo.</summary>
    private string? SetTempo(double bpm)
    {
        _clockPanel.SetBpm(bpm);
        return _engine.Config.IsModuleOn(HubModules.Clock) ? null : "the MIDI clock module is off";
    }

    /// <summary>For scenes: select an RC-5 memory through its page, or straight to its port if that module is off.</summary>
    private string? SelectRc5Memory(int memory)
    {
        if (_engine.Config.IsModuleOn(HubModules.Rc5)) return _rc5Panel.SelectMemory(memory);
        var rc5 = _engine.Config.Rc5;
        var output = rc5.Output ?? _engine.AvailableOutputs.Select(d => d.Name).FirstOrDefault(Rc5.IsRc5);
        return output == null ? "no RC-5 found" : _engine.Send(output, Rc5.Memory(rc5.Channel, memory, rc5.FirstProgram));
    }

    /// <summary>Same for a BOSS RC-5.</summary>
    private void SuggestRc5Module()
    {
        if (_rc5HintShown || _engine.Config.IsModuleOn(HubModules.Rc5)) return;
        if (!_engine.AvailableOutputs.Any(d => Rc5.IsRc5(d.Name))) return;
        _rc5HintShown = true;
        SetStatus("A BOSS RC-5 is connected: switch on the RC-5 module in Settings to control it from here.");
    }

    private void ShowSettings()
    {
        using var dialog = new SettingsForm(_engine.Config);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        MarkDirty();
        ApplyModules();
    }

    private void RestoreMainWindow()
    {
        var saved = _engine.Config.MainWindow;
        if (saved == null) return;
        var rect = new Rectangle(saved.X, saved.Y, saved.Width, saved.Height);
        if (!ModuleWindow.IsOnScreen(rect)) return;
        StartPosition = FormStartPosition.Manual;
        Bounds = rect;
        if (saved.Maximized) WindowState = FormWindowState.Maximized;
    }

    private void RememberMainWindow()
    {
        if (WindowState == FormWindowState.Minimized || !Visible) return;
        var r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        _engine.Config.MainWindow = new WindowPlacement
        {
            X = r.X, Y = r.Y, Width = r.Width, Height = r.Height,
            Maximized = WindowState == FormWindowState.Maximized,
        };
    }
}

/// <summary>A module popped out of the main window, e.g. to put it on a second screen.</summary>
internal sealed class ModuleWindow : Form
{
    public ModuleWindow(string title, Control page)
    {
        Text = title;
        Icon = AppIcon.Load();
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont ?? Font;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        MinimumSize = new Size(600, 420);
        ShowInTaskbar = true;
        Theme.DarkTitleBar(this);
        Controls.Add(page);

        ResizeEnd += (_, _) => PlacementChanged?.Invoke(Placement());
        Resize += (_, _) => { if (WindowState != FormWindowState.Minimized) PlacementChanged?.Invoke(Placement()); };
    }

    /// <summary>Set before closing on purpose (docking the module or quitting), so the close isn't turned into "dock".</summary>
    public bool ClosingOnPurpose { get; set; }

    public event Action<WindowPlacement>? PlacementChanged;

    /// <summary>Takes the page out before the window is disposed, so the page survives.</summary>
    public void Release(Control page) => Controls.Remove(page);

    public void Place(WindowPlacement? saved, Rectangle near)
    {
        StartPosition = FormStartPosition.Manual;
        var rect = saved == null ? Rectangle.Empty : new Rectangle(saved.X, saved.Y, saved.Width, saved.Height);
        if (saved == null || !IsOnScreen(rect))
        {
            // First time: put it on another screen if there is one, otherwise next to the main window.
            var other = Screen.AllScreens.FirstOrDefault(s => !s.Bounds.Contains(near.Location + new Size(near.Width / 2, near.Height / 2)));
            var area = (other ?? Screen.FromRectangle(near)).WorkingArea;
            var size = new Size(Math.Min(1200, area.Width - 40), Math.Min(840, area.Height - 40));
            rect = other != null
                ? new Rectangle(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2, size.Width, size.Height)
                : new Rectangle(Math.Min(near.X + 60, area.Right - size.Width), Math.Min(near.Y + 60, area.Bottom - size.Height), size.Width, size.Height);
        }
        Bounds = rect;
        if (saved?.Maximized == true) WindowState = FormWindowState.Maximized;
    }

    public WindowPlacement Placement()
    {
        var r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        return new WindowPlacement
        {
            X = r.X, Y = r.Y, Width = r.Width, Height = r.Height,
            Maximized = WindowState == FormWindowState.Maximized,
        };
    }

    /// <summary>True if enough of the window is on a connected screen to grab it (screens get unplugged).</summary>
    public static bool IsOnScreen(Rectangle rect)
    {
        if (rect.Width < 100 || rect.Height < 100) return false;
        var title = new Rectangle(rect.X + 40, rect.Y, Math.Max(1, rect.Width - 80), 30);
        return Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(title));
    }
}
