using System.Drawing.Drawing2D;
using MidiHub.Core;
using MidiHub.Midi;

namespace MidiHub.UI;

/// <summary>
/// The list of MIDI devices as cards: colour, icon, name, IN/OUT chips and a live status light.
/// A device with both an input and an output port (most USB keyboards) is one card, unless Windows lists
/// several devices under that name: then input and output may be different cables and get separate cards.
/// Drag a card onto the board to place all its ports, or a chip to place one port; click to find or place;
/// right-click for colour, icon and nickname. The scrollbar on the right can be dragged.
/// </summary>
internal sealed class DevicePanel : Control
{
    private const float CardH = 64, Gap = 8, Pad = 4;

    private sealed class Card
    {
        public string Device = "";
        public string StyleKey = "";
        public bool HasIn, HasOut, Online;
        /// <summary>One port of an ambiguously named device, shown on its own.</summary>
        public bool Split;
        public RectangleF Rect, InChip, OutChip;
    }

    private readonly HubEngine _engine;
    private readonly List<Card> _cards = new();
    private readonly ToolTip _tip = new() { InitialDelay = 500 };
    private float _scroll;
    private float _contentHeight;
    private Card? _hover;
    private Point _downAt;
    private string? _dragKey;
    private string _signature = "";
    private string? _lastTip;
    private int _offlineStart = -1;
    private bool _thumbDrag;
    private float _thumbGrab;

    public event Action<string>? RevealRequested;
    public event Action<string>? PlaceRequested;
    public event Action<string>? StyleRequested;
    public event Action<string>? RenameRequested;
    public event Action<string>? TestNoteRequested;

    public DevicePanel(HubEngine engine)
    {
        _engine = engine;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Theme.Background;
    }

    private float S => DeviceDpi / 96f;

    // ------------------------------------------------------------ model

    public void Rebuild()
    {
        _cards.Clear();
        var online = new List<string>();
        foreach (var d in _engine.AvailableInputs.Concat(_engine.AvailableOutputs))
            if (!online.Contains(d.Name)) online.Add(d.Name);
        var allNames = _engine.AllDeviceNames();
        foreach (var name in online)
        {
            AddCards(name, online: true,
                _engine.AvailableInputs.Any(d => d.Name == name),
                _engine.AvailableOutputs.Any(d => d.Name == name), allNames);
        }

        // Devices that are on the board or in a route but not plugged in right now.
        var known = _engine.Config.Board.Keys
            .Concat(_engine.Config.Routes.SelectMany(r => new[] { BoardKeys.Input(r.Input), BoardKeys.Output(r.Output) }))
            .Where(k => BoardKeys.Device(k).Length > 0)
            .ToList();
        _offlineStart = _cards.Count;
        foreach (var name in known.Select(BoardKeys.Device).Distinct().Where(n => !online.Contains(n)).OrderBy(n => n))
        {
            AddCards(name, online: false,
                known.Contains(BoardKeys.Input(name)), known.Contains(BoardKeys.Output(name)), allNames);
        }
        if (_offlineStart == _cards.Count) _offlineStart = -1;
        Relayout();
        ClampScroll();
        Relayout();
    }

    private void AddCards(string name, bool online, bool hasIn, bool hasOut, List<string> allNames)
    {
        if (hasIn && hasOut && DeviceNaming.IsAmbiguous(name, allNames))
        {
            _cards.Add(new Card { Device = name, Online = online, HasIn = true, Split = true, StyleKey = BoardKeys.Input(name) });
            _cards.Add(new Card { Device = name, Online = online, HasOut = true, Split = true, StyleKey = BoardKeys.Output(name) });
            return;
        }
        var firstPort = hasIn ? BoardKeys.Input(name) : BoardKeys.Output(name);
        _cards.Add(new Card
        {
            Device = name,
            Online = online,
            HasIn = hasIn,
            HasOut = hasOut,
            Split = DeviceNaming.IsAmbiguous(name, allNames),
            StyleKey = DeviceStyles.KeyFor(firstPort, allNames),
        });
    }

    private const float TrackW = 12;

    /// <summary>The scrollbar thumb, or empty when everything fits.</summary>
    private RectangleF ThumbRect()
    {
        if (_contentHeight <= Height || Height <= 0) return RectangleF.Empty;
        float s = S;
        float h = Math.Max(28 * s, Height * (float)Height / _contentHeight);
        float y = _scroll / (_contentHeight - Height) * (Height - h);
        return new RectangleF(Width - TrackW * s, y, TrackW * s, h);
    }

    private void ScrollTo(float value)
    {
        _scroll = value;
        ClampScroll();
        Relayout();
    }

    private void Relayout()
    {
        float s = S, y = Pad * s - _scroll;
        for (int i = 0; i < _cards.Count; i++)
        {
            if (i == _offlineStart) y += 26 * s;
            var c = _cards[i];
            c.Rect = new RectangleF(Pad * s, y, Width - 2 * Pad * s - TrackW * s, CardH * s);
            float chipY = c.Rect.Y + 36 * s, chipH = 18 * s;
            float x = c.Rect.X + 60 * s;
            c.InChip = c.HasIn ? new RectangleF(x, chipY, 40 * s, chipH) : RectangleF.Empty;
            if (c.HasIn) x += 46 * s;
            c.OutChip = c.HasOut ? new RectangleF(x, chipY, 48 * s, chipH) : RectangleF.Empty;
            y += (CardH + Gap) * s;
        }
        _contentHeight = y + _scroll + Pad * s;
        Invalidate();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        ClampScroll();
        Relayout();
    }

    private void ClampScroll() => _scroll = Math.Clamp(_scroll, 0, Math.Max(0, _contentHeight - Height));

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        ScrollTo(_scroll - e.Delta / 120f * 60 * S);
    }

    /// <summary>Called by the UI timer; repaints only when a light changes.</summary>
    public void Tick()
    {
        long now = Environment.TickCount64;
        var sig = string.Concat(_cards.Select(c => (Flashing(c, now) ? '1' : '0')));
        if (sig != _signature)
        {
            _signature = sig;
            Invalidate();
        }
    }

    private bool Flashing(Card c, long now)
    {
        long a = Math.Max(c.HasIn ? _engine.InputActivity(c.Device) : 0, c.HasOut ? _engine.OutputActivity(c.Device) : 0);
        return a != 0 && now - a < 140;
    }

    private bool OnBoard(string key) => _engine.Config.Board.ContainsKey(key);

    // ------------------------------------------------------------ painting

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float s = S;
        g.Clear(Theme.Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        if (_cards.Count == 0)
        {
            TextRenderer.DrawText(g, "No MIDI devices found.\n\nPlug in a USB-MIDI keyboard or adapter; it appears here automatically.",
                Font, new Rectangle(8, 8, Width - 16, Height - 16), Theme.SubText, TextFormatFlags.WordBreak);
            return;
        }

        long now = Environment.TickCount64;
        using var bold = new Font(Font.FontFamily, Font.Size * 1.05f, FontStyle.Bold);
        using var small = new Font(Font.FontFamily, Font.Size * 0.8f, FontStyle.Bold);

        for (int i = 0; i < _cards.Count; i++)
        {
            var c = _cards[i];
            if (i == _offlineStart)
            {
                TextRenderer.DrawText(g, "NOT CONNECTED", small,
                    new Point((int)(c.Rect.X + 4 * s), (int)(c.Rect.Y - 20 * s)), Theme.SubText);
            }
            if (c.Rect.Bottom < 0 || c.Rect.Top > Height) continue;

            var color = Theme.Parse(DeviceStyles.ColorOf(_engine.Config, c.StyleKey));
            var kind = DeviceStyles.KindOf(_engine.Config, c.StyleKey);
            bool hover = ReferenceEquals(c, _hover);

            using (var path = DeviceIcons.RoundedRect(c.Rect, 10 * s))
            {
                using var bg = new SolidBrush(hover ? Theme.SurfaceHover : Theme.Surface);
                g.FillPath(bg, path);
                var oldClip = g.Clip;
                g.SetClip(path);
                using (var stripe = new SolidBrush(c.Online ? color : Theme.Offline))
                    g.FillRectangle(stripe, c.Rect.X, c.Rect.Y, 4 * s, c.Rect.Height);
                g.Clip = oldClip;
            }

            var badge = new RectangleF(c.Rect.X + 14 * s, c.Rect.Y + 12 * s, 38 * s, 38 * s);
            DeviceIcons.DrawBadge(g, kind, badge, color, dim: !c.Online);

            string title = c.Split
                ? (c.HasIn ? _engine.Config.AliasOf(BoardKeys.Input(c.Device)) : _engine.Config.AliasOf(BoardKeys.Output(c.Device))) ?? c.Device
                : _engine.Config.AliasOf(BoardKeys.Input(c.Device)) ?? _engine.Config.AliasOf(BoardKeys.Output(c.Device)) ?? c.Device;
            var titleRect = new Rectangle((int)(c.Rect.X + 60 * s), (int)(c.Rect.Y + 9 * s), (int)(c.Rect.Width - 84 * s), (int)(22 * s));
            TextRenderer.DrawText(g, title, bold, titleRect, c.Online ? Theme.Text : Theme.SubText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            if (c.HasIn) DrawChip(g, c.InChip, "IN", OnBoard(BoardKeys.Input(c.Device)), color, small, c.Online);
            if (c.HasOut) DrawChip(g, c.OutChip, "OUT", OnBoard(BoardKeys.Output(c.Device)), color, small, c.Online);

            if (title != c.Device)
            {
                float x = Math.Max(c.InChip.Right, c.OutChip.Right) + 8 * s;
                TextRenderer.DrawText(g, c.Device, Font,
                    new Rectangle((int)x, (int)c.InChip.Y - 1, (int)(c.Rect.Right - x - 8 * s), (int)(20 * s)), Theme.SubText,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            // status light
            var state = StateOf(c);
            Color light = state switch
            {
                DeviceState.Offline => Theme.Offline,
                DeviceState.Error => Theme.Error,
                _ => Flashing(c, now) ? Theme.Activity : Theme.Online,
            };
            float lr = (Flashing(c, now) ? 6 : 4.5f) * s;
            var lc = new PointF(c.Rect.Right - 16 * s, c.Rect.Y + 20 * s);
            if (Flashing(c, now))
            {
                using var glow = new SolidBrush(Color.FromArgb(70, light));
                g.FillEllipse(glow, lc.X - lr * 2, lc.Y - lr * 2, lr * 4, lr * 4);
            }
            using (var lb = new SolidBrush(light)) g.FillEllipse(lb, lc.X - lr, lc.Y - lr, lr * 2, lr * 2);
        }

        // scrollbar: a draggable thumb in a faint track
        var thumb = ThumbRect();
        if (!thumb.IsEmpty)
        {
            using (var track = new SolidBrush(Theme.Surface))
                g.FillRectangle(track, Width - TrackW * s, 0, TrackW * s, Height);
            var bar = RectangleF.Inflate(thumb, -3 * s, -2 * s);
            using var path = DeviceIcons.RoundedRect(bar, bar.Width / 2);
            using var sb = new SolidBrush(_thumbDrag ? Theme.SubText : Theme.Border);
            g.FillPath(sb, path);
        }
    }

    private void DrawChip(Graphics g, RectangleF r, string text, bool onBoard, Color color, Font font, bool online)
    {
        float s = S;
        using var path = DeviceIcons.RoundedRect(r, r.Height / 2);
        if (onBoard && online)
        {
            using var b = new SolidBrush(Theme.Mix(color, Theme.Surface, 0.55f));
            g.FillPath(b, path);
        }
        using (var p = new Pen(online ? Theme.Mix(color, Theme.Text, 0.25f) : Theme.Offline, 1.2f * s)) g.DrawPath(p, path);
        TextRenderer.DrawText(g, (onBoard ? "✓ " : "") + text, font, Rectangle.Round(r), online ? Theme.Text : Theme.SubText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    private DeviceState StateOf(Card c)
    {
        var states = new List<DeviceState>();
        if (c.HasIn) states.Add(_engine.InputStatus(c.Device).State);
        if (c.HasOut) states.Add(_engine.OutputStatus(c.Device).State);
        if (states.Contains(DeviceState.Error)) return DeviceState.Error;
        if (states.Count == 0 || states.All(st => st == DeviceState.Offline)) return DeviceState.Offline;
        return states.Contains(DeviceState.Open) ? DeviceState.Open : DeviceState.Idle;
    }

    // ------------------------------------------------------------ mouse

    private Card? CardAt(Point p) => _cards.FirstOrDefault(c => c.Rect.Contains(p));

    /// <summary>
    /// The board keys under the mouse, newline-separated: a chip picks that port; the card body picks
    /// every port of the card that is not on the board yet (or all of them, if all are).
    /// </summary>
    private string? KeysAt(Card c, Point p)
    {
        if (c.HasIn && c.InChip.Contains(p)) return BoardKeys.Input(c.Device);
        if (c.HasOut && c.OutChip.Contains(p)) return BoardKeys.Output(c.Device);
        var ports = new List<string>();
        if (c.HasIn) ports.Add(BoardKeys.Input(c.Device));
        if (c.HasOut) ports.Add(BoardKeys.Output(c.Device));
        var missing = ports.Where(k => !OnBoard(k)).ToList();
        var keys = missing.Count > 0 ? missing : ports;
        return keys.Count > 0 ? string.Join("\n", keys) : null;
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        // Take the mouse wheel even when Windows sends it to the focused control (not the one under the pointer).
        if (FindForm() is { } form && form == Form.ActiveForm && form.ActiveControl is not TextBoxBase) Focus();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var thumb = ThumbRect();
        if (e.Button == MouseButtons.Left && !thumb.IsEmpty && e.X >= Width - TrackW * S)
        {
            if (thumb.Contains(e.Location)) _thumbGrab = e.Y - thumb.Y;
            else
            {
                // click in the track: jump so the thumb centres on the pointer
                _thumbGrab = thumb.Height / 2;
                ThumbDragTo(e.Y);
            }
            _thumbDrag = true;
            Invalidate();
            return;
        }
        var c = CardAt(e.Location);
        if (c == null) return;
        if (e.Button == MouseButtons.Left)
        {
            _downAt = e.Location;
            _dragKey = KeysAt(c, e.Location);
        }
        else if (e.Button == MouseButtons.Right)
        {
            ShowMenu(c, e.Location);
        }
    }

    private void ThumbDragTo(int mouseY)
    {
        var thumb = ThumbRect();
        if (thumb.IsEmpty) return;
        float range = Height - thumb.Height;
        if (range <= 0) return;
        ScrollTo((mouseY - _thumbGrab) / range * (_contentHeight - Height));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_thumbDrag)
        {
            ThumbDragTo(e.Y);
            return;
        }
        if (_dragKey != null && e.Button == MouseButtons.Left &&
            (Math.Abs(e.X - _downAt.X) > SystemInformation.DragSize.Width || Math.Abs(e.Y - _downAt.Y) > SystemInformation.DragSize.Height))
        {
            var key = _dragKey;
            _dragKey = null;
            DoDragDrop(new DataObject(PatchCanvas.DragFormat, key), DragDropEffects.Copy);
            return;
        }

        var c = CardAt(e.Location);
        if (!ReferenceEquals(c, _hover))
        {
            _hover = c;
            Invalidate();
        }
        Cursor = c != null ? Cursors.Hand : Cursors.Default;

        string? tip = null;
        if (c != null)
        {
            bool overChip = (c.HasIn && c.InChip.Contains(e.Location)) || (c.HasOut && c.OutChip.Contains(e.Location));
            tip = c.Device + (c.Online ? "" : "  (not plugged in)") + "\n" +
                  (c.Split ? (c.HasIn ? "Input port only: " : "Output port only: ") +
                             "Windows lists several devices with this name, so its IN and OUT may be different cables.\n" : "") +
                  (overChip ? "Drag this port onto the board, or click to find / place it."
                            : "Drag onto the board (all its ports) · click to find or place · right-click for colour, icon and nickname");
        }
        if (tip != _lastTip)
        {
            _lastTip = tip;
            _tip.SetToolTip(this, tip);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_thumbDrag)
        {
            _thumbDrag = false;
            Invalidate();
            return;
        }
        if (_dragKey == null || e.Button != MouseButtons.Left) return;
        var keys = _dragKey.Split('\n');
        _dragKey = null;
        var missing = keys.Where(k => !OnBoard(k)).ToList();
        if (missing.Count == 0) RevealRequested?.Invoke(keys[0]);
        else foreach (var k in missing) PlaceRequested?.Invoke(k);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = null;
        Invalidate();
    }

    private void ShowMenu(Card c, Point at)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripLabel(c.Device) { Font = new Font(Font, FontStyle.Bold) });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Colour && icon…", null, (_, _) => StyleRequested?.Invoke(c.StyleKey));
        if (c.HasIn) menu.Items.Add("Nickname for input (IN)…", null, (_, _) => RenameRequested?.Invoke(BoardKeys.Input(c.Device)));
        if (c.HasOut) menu.Items.Add("Nickname for output (OUT)…", null, (_, _) => RenameRequested?.Invoke(BoardKeys.Output(c.Device)));
        menu.Items.Add(new ToolStripSeparator());
        foreach (var (has, key, label) in new[]
                 {
                     (c.HasIn, BoardKeys.Input(c.Device), "input (IN)"),
                     (c.HasOut, BoardKeys.Output(c.Device), "output (OUT)"),
                 })
        {
            if (!has) continue;
            var k = key;
            if (OnBoard(k)) menu.Items.Add($"Find {label} on the board", null, (_, _) => RevealRequested?.Invoke(k));
            else menu.Items.Add($"Put {label} on the board", null, (_, _) => PlaceRequested?.Invoke(k));
        }
        if (c.HasOut && c.Online)
        {
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Send test note", null, (_, _) => TestNoteRequested?.Invoke(c.Device));
        }
        menu.Show(this, at);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Relayout();
    }
}
