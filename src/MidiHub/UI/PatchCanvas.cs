using System.Drawing.Drawing2D;
using MidiHub.Core;
using MidiHub.Midi;

namespace MidiHub.UI;

/// <summary>
/// The patch board: MIDI devices are blocks, routes are wires between them.
///
/// • Input devices (keyboards, adapter MIDI IN) have a ● on the right: MIDI comes out of it.
/// • Output devices (synths, adapter MIDI OUT) have a ● on the left: MIDI goes into it.
/// • Drag from one ● to another to connect. Click a wire to select it; Delete removes it;
///   double-click for split / channel / transpose settings.
/// • Drag blocks by their body; drag empty space to pan.
/// • Devices are dropped onto the board from the device palette (drag &amp; drop, data format <see cref="DragFormat"/>).
/// </summary>
public sealed class PatchCanvas : Control
{
    public const string DragFormat = "MidiHub.BoardKey";

    private const float NodeW = 210, NodeH = 60, HeaderH = 24, PortR = 8, Snap = 10;

    private static readonly Color Background = Color.FromArgb(26, 27, 33);
    private static readonly Color GridDot = Color.FromArgb(48, 51, 61);
    private static readonly Color NodeBody = Theme.Surface;
    private static readonly Color OfflineAccent = Theme.Offline;
    private static readonly Color ErrorAccent = Theme.Error;
    private static readonly Color WireColor = Color.FromArgb(110, 170, 255);
    private static readonly Color WireActive = Color.FromArgb(120, 235, 130);
    private static readonly Color WireOff = Color.FromArgb(95, 98, 108);
    private static readonly Color WireBroken = Color.FromArgb(200, 90, 90);
    private static readonly Color SelectColor = Color.FromArgb(255, 210, 80);
    private static readonly Color TextColor = Color.FromArgb(235, 236, 240);
    private static readonly Color SubTextColor = Color.FromArgb(160, 164, 175);

    private sealed class Node
    {
        public string Key = "";
        public string Device = "";
        public bool IsInput;
        public RectangleF Rect;
        public PointF Port;
    }

    private sealed class Wire
    {
        public Route Route = null!;
        public PointF[] Points = Array.Empty<PointF>();
        public PointF Mid;
        public RectangleF Label;
        public string LabelText = "";
    }

    private readonly HubEngine _engine;
    private readonly List<Node> _nodes = new();
    private readonly List<Wire> _wires = new();
    private readonly ToolTip _tip = new() { InitialDelay = 400 };

    private Node? _selectedNode;
    private Route? _selectedRoute;
    private Node? _dragNode;
    private SizeF _dragOffset;
    private bool _dragMoved;
    private Node? _wireFrom;
    private PointF _wireEnd;
    private Node? _wireTarget;
    private bool _panning;
    private Point _panStart;
    private PointF _panOrigin;
    private PointF _pan;
    private string _activitySignature = "";
    private string? _lastTip;

    /// <summary>Routes were added, removed or switched on/off: the app should re-apply routing.</summary>
    public event Action? RoutesChanged;

    /// <summary>Blocks were placed, moved or removed (no routing change).</summary>
    public event Action? BoardChanged;

    public event Action<Route>? EditRouteRequested;
    public event Action<string, string>? AddRouteRequested;
    public event Action<string>? RenameRequested;
    public event Action<string, int>? TestNoteRequested;
    public event Action<string>? ResetControllersRequested;
    /// <summary>Open the FLOW 8 panel (with the output to use, or null to pick it automatically).</summary>
    public event Action<string?>? Flow8Requested;
    public event Action<string>? StyleRequested;

    public PatchCanvas(HubEngine engine)
    {
        _engine = engine;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Background;
        AllowDrop = true;
        TabStop = true;
    }

    private float _zoom = 1f;
    private Font? _zoomFont;
    private bool _fittedOnce;

    public const float MinZoom = 0.35f, MaxZoom = 2f;

    /// <summary>Pixels per board unit: screen DPI times zoom.</summary>
    private float S => DeviceDpi / 96f * _zoom;

    /// <summary>The control's font scaled with the zoom.</summary>
    private Font ZoomFont => _zoomFont ??= new Font(Font.FontFamily, Math.Max(5f, Font.Size * _zoom), Font.Style);

    public float Zoom => _zoom;

    /// <summary>Zooms around a point on screen (default: the centre), keeping that point still.</summary>
    public void SetZoom(float zoom, PointF? around = null)
    {
        zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        if (Math.Abs(zoom - _zoom) < 0.001f) return;
        var anchor = around ?? new PointF(Width / 2f, Height / 2f);
        float boardX = (anchor.X - _pan.X) / S, boardY = (anchor.Y - _pan.Y) / S;
        _zoom = zoom;
        _zoomFont?.Dispose();
        _zoomFont = null;
        _pan = new PointF(anchor.X - boardX * S, anchor.Y - boardY * S);
        Relayout();
        ZoomChanged?.Invoke();
    }

    public event Action? ZoomChanged;

    /// <summary>Zooms and pans so every block is visible.</summary>
    public void FitAll()
    {
        var board = _engine.Config.Board;
        if (board.Count == 0 || Width < 50 || Height < 50)
        {
            _pan = PointF.Empty;
            SetZoom(1f);
            Relayout();
            return;
        }
        float minX = board.Values.Min(p => p.X), minY = board.Values.Min(p => p.Y);
        float maxX = board.Values.Max(p => p.X) + NodeW, maxY = board.Values.Max(p => p.Y) + NodeH;
        const float margin = 40;
        float dpi = DeviceDpi / 96f;
        float zoom = Math.Min((Width - 2 * margin) / ((maxX - minX) * dpi), (Height - 2 * margin) / ((maxY - minY) * dpi));
        _zoom = Math.Clamp(Math.Min(zoom, 1.25f), MinZoom, MaxZoom);
        _zoomFont?.Dispose();
        _zoomFont = null;
        float s = S;
        _pan = new PointF(
            (Width - (maxX - minX) * s) / 2 - minX * s,
            (Height - (maxY - minY) * s) / 2 - minY * s);
        Relayout();
        ZoomChanged?.Invoke();
    }

    /// <summary>Centres the view on a block and selects it (used by the device list).</summary>
    public void Reveal(string key)
    {
        var node = _nodes.FirstOrDefault(n => n.Key == key);
        if (node == null) return;
        _pan = new PointF(_pan.X + Width / 2f - node.Rect.X - node.Rect.Width / 2,
                          _pan.Y + Height / 2f - node.Rect.Y - node.Rect.Height / 2);
        _selectedNode = node;
        _selectedRoute = null;
        Relayout();
        Focus();
    }

    private bool AnyNodeOffScreen() =>
        _nodes.Any(n => n.Rect.Right < 10 || n.Rect.Bottom < 10 || n.Rect.Left > Width - 10 || n.Rect.Top > Height - 10);

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        // The first time the board has a real size, make sure nothing saved earlier is out of sight.
        if (!_fittedOnce && Width > 100 && Height > 100 && _nodes.Count > 0)
        {
            _fittedOnce = true;
            Relayout();
            if (AnyNodeOffScreen()) FitAll();
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        SetZoom(_zoom * (e.Delta > 0 ? 1.15f : 1 / 1.15f), e.Location);
    }

    // ------------------------------------------------------------ model

    /// <summary>Re-reads devices and routes. Devices used by a route are always put on the board.</summary>
    public void Rebuild()
    {
        var board = _engine.Config.Board;
        if (board.Count > 0)
        {
            float minX = board.Values.Min(p => p.X), minY = board.Values.Min(p => p.Y);
            if (minX < 0 || minY < 0)
            {
                foreach (var p in board.Values)
                {
                    p.X -= Math.Min(0, minX);
                    p.Y -= Math.Min(0, minY);
                }
                _fittedOnce = false; // re-check visibility once laid out
            }
        }
        foreach (var r in _engine.Config.Routes)
        {
            if (r.Input.Length > 0) EnsureOnBoard(BoardKeys.Input(r.Input));
            if (r.Output.Length > 0) EnsureOnBoard(BoardKeys.Output(r.Output));
        }

        var order = _nodes.Select(n => n.Key).ToList(); // keep z-order stable
        _nodes.Clear();
        foreach (var key in board.Keys.OrderBy(k => order.IndexOf(k) is var i && i < 0 ? int.MaxValue : i))
        {
            _nodes.Add(new Node { Key = key, Device = BoardKeys.Device(key), IsInput = BoardKeys.IsInput(key) });
        }
        if (_selectedNode != null) _selectedNode = _nodes.FirstOrDefault(n => n.Key == _selectedNode.Key);
        if (_selectedRoute != null && !_engine.Config.Routes.Contains(_selectedRoute)) _selectedRoute = null;
        Relayout();
        if (!_fittedOnce && Width > 100 && Height > 100 && _nodes.Count > 0)
        {
            _fittedOnce = true;
            if (AnyNodeOffScreen()) FitAll();
        }
    }

    /// <summary>Puts a device on the board at a free spot in its column (no-op if it is already there).</summary>
    public void EnsureOnBoard(string key)
    {
        var board = _engine.Config.Board;
        if (board.ContainsKey(key)) return;
        bool isInput = BoardKeys.IsInput(key);
        float x = isInput ? 40 : 480;
        float y = 40;
        while (board.Values.Any(p => Math.Abs(p.X - x) < NodeW && Math.Abs(p.Y - y) < NodeH + 10)) y += NodeH + 30;
        board[key] = new BoardPosition { X = x, Y = y };
    }

    public void PlaceDevice(string key, Point? clientPoint = null)
    {
        if (clientPoint is { } pt)
        {
            float x = (pt.X - _pan.X) / S - NodeW / 2;
            float y = (pt.Y - _pan.Y) / S - NodeH / 2;
            _engine.Config.Board[key] = new BoardPosition { X = Math.Max(0, SnapTo(x)), Y = Math.Max(0, SnapTo(y)) };
        }
        else
        {
            EnsureOnBoard(key);
        }
        Rebuild();
        _selectedNode = _nodes.FirstOrDefault(n => n.Key == key);
        _selectedRoute = null;
        BoardChanged?.Invoke();
    }

    /// <summary>Lines everything up: inputs in a column on the left, outputs on the right.</summary>
    public void ArrangeAutomatically()
    {
        var board = _engine.Config.Board;
        var inputs = board.Keys.Where(BoardKeys.IsInput).OrderBy(k => k).ToList();
        var outputs = board.Keys.Where(k => !BoardKeys.IsInput(k)).OrderBy(k => k).ToList();
        for (int i = 0; i < inputs.Count; i++) board[inputs[i]] = new BoardPosition { X = 40, Y = 40 + i * (NodeH + 30) };
        for (int i = 0; i < outputs.Count; i++) board[outputs[i]] = new BoardPosition { X = 480, Y = 40 + i * (NodeH + 30) };
        Rebuild();
        FitAll();
        BoardChanged?.Invoke();
    }

    private static float SnapTo(float v) => MathF.Round(v / Snap) * Snap;

    private void Relayout()
    {
        float s = S;
        foreach (var n in _nodes)
        {
            var p = _engine.Config.Board.TryGetValue(n.Key, out var bp) ? bp : new BoardPosition();
            n.Rect = new RectangleF(p.X * s + _pan.X, p.Y * s + _pan.Y, NodeW * s, NodeH * s);
            float py = n.Rect.Top + (HeaderH + (NodeH - HeaderH) / 2) * s;
            n.Port = n.IsInput ? new PointF(n.Rect.Right, py) : new PointF(n.Rect.Left, py);
        }

        _wires.Clear();
        var byKey = _nodes.ToDictionary(n => n.Key);
        foreach (var group in _engine.Config.Routes.GroupBy(r => (r.Input, r.Output)))
        {
            if (!byKey.TryGetValue(BoardKeys.Input(group.Key.Input), out var from)) continue;
            if (!byKey.TryGetValue(BoardKeys.Output(group.Key.Output), out var to)) continue;
            var routes = group.ToList();
            for (int i = 0; i < routes.Count; i++)
            {
                float spread = (i - (routes.Count - 1) / 2f) * 26 * s;
                _wires.Add(MakeWire(routes[i], from.Port, to.Port, spread));
            }
        }
        Invalidate();
    }

    private Wire MakeWire(Route route, PointF p0, PointF p3, float spread)
    {
        float s = S;
        float dx = Math.Max(70 * s, Math.Abs(p3.X - p0.X) / 2);
        var c1 = new PointF(p0.X + dx, p0.Y + spread);
        var c2 = new PointF(p3.X - dx, p3.Y + spread);
        const int steps = 32;
        var pts = new PointF[steps + 1];
        for (int i = 0; i <= steps; i++) pts[i] = Bezier(p0, c1, c2, p3, i / (float)steps);

        var wire = new Wire { Route = route, Points = pts, Mid = Bezier(p0, c1, c2, p3, 0.5f) };
        if (!route.IsPlain || !route.Enabled)
        {
            var text = route.Name.Length > 0 ? route.Name : route.Describe();
            if (!route.Enabled) text = "off · " + text;
            if (text.Length > 42) text = text[..41] + "…";
            wire.LabelText = text;
            var size = TextRenderer.MeasureText(text, ZoomFont);
            wire.Label = new RectangleF(wire.Mid.X - size.Width / 2f - 6 * s, wire.Mid.Y - size.Height / 2f - 2 * s,
                size.Width + 12 * s, size.Height + 4 * s);
        }
        return wire;
    }

    private static PointF Bezier(PointF a, PointF b, PointF c, PointF d, float t)
    {
        float u = 1 - t;
        float w0 = u * u * u, w1 = 3 * u * u * t, w2 = 3 * u * t * t, w3 = t * t * t;
        return new PointF(w0 * a.X + w1 * b.X + w2 * c.X + w3 * d.X, w0 * a.Y + w1 * b.Y + w2 * c.Y + w3 * d.Y);
    }

    // ------------------------------------------------------------ activity

    /// <summary>Called by the UI timer; repaints only when an activity light changes.</summary>
    public void Tick()
    {
        long now = Environment.TickCount64;
        var sig = new System.Text.StringBuilder();
        foreach (var n in _nodes) sig.Append(IsFlashing(n, now) ? '1' : '0');
        var signature = sig.ToString();
        if (signature != _activitySignature)
        {
            _activitySignature = signature;
            Invalidate();
        }
    }

    private bool IsFlashing(Node n, long now)
    {
        long last = n.IsInput ? _engine.InputActivity(n.Device) : _engine.OutputActivity(n.Device);
        return last != 0 && now - last < 140;
    }

    private DeviceStatus StatusOf(Node n) => n.IsInput ? _engine.InputStatus(n.Device) : _engine.OutputStatus(n.Device);

    // ------------------------------------------------------------ painting

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float s = S;
        g.Clear(Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        // dot grid
        float step = 20 * s;
        float ox = ((_pan.X % step) + step) % step, oy = ((_pan.Y % step) + step) % step;
        using (var dot = new SolidBrush(GridDot))
        {
            for (float x = ox; x < Width; x += step)
            for (float y = oy; y < Height; y += step)
                g.FillRectangle(dot, x, y, 1.6f * s, 1.6f * s);
        }

        if (_nodes.Count == 0)
        {
            DrawHint(g, "Drag your MIDI devices from the list on the left and drop them here.\n\n" +
                        "Then drag from a block's ● to another block's ● to connect them.\n" +
                        "Keyboards (inputs) send from their right side; synths and MIDI OUTs (outputs) receive on their left.");
            return;
        }

        long now = Environment.TickCount64;

        foreach (var w in _wires) DrawWire(g, w, now);

        if (_wireFrom != null)
        {
            var end = _wireTarget?.Port ?? _wireEnd;
            var a = _wireFrom.IsInput ? _wireFrom.Port : end;
            var b = _wireFrom.IsInput ? end : _wireFrom.Port;
            var temp = MakeWire(new Route(), a, b, 0);
            using var pen = new Pen(_wireTarget != null ? WireActive : WireColor, 2.5f * s) { DashStyle = DashStyle.Dash };
            g.DrawLines(pen, temp.Points);
        }

        foreach (var n in _nodes) DrawNode(g, n, now);
    }

    private void DrawWire(Graphics g, Wire w, long now)
    {
        float s = S;
        var r = w.Route;
        bool active = _engine.IsRouteActive(r.Id);
        bool flowing = active && now - _engine.InputActivity(r.Input) < 140;
        Color color = !r.Enabled ? WireOff : !active ? WireBroken : flowing ? WireActive : WireColor;
        bool selected = ReferenceEquals(r, _selectedRoute);

        if (selected)
        {
            using var glow = new Pen(Color.FromArgb(90, SelectColor), 8 * s);
            g.DrawLines(glow, w.Points);
        }
        using (var pen = new Pen(color, (selected ? 3.5f : 2.5f) * s))
        {
            if (!r.Enabled || !active) pen.DashStyle = DashStyle.Dash;
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            g.DrawLines(pen, w.Points);
        }

        // little arrow in the middle showing the direction of flow
        int mid = w.Points.Length / 2;
        var p1 = w.Points[mid - 1];
        var p2 = w.Points[mid + 1];
        float ang = MathF.Atan2(p2.Y - p1.Y, p2.X - p1.X);
        if (w.LabelText.Length == 0)
        {
            var tip = w.Mid;
            float len = 9 * s;
            var arrow = new[]
            {
                new PointF(tip.X + MathF.Cos(ang) * len / 2, tip.Y + MathF.Sin(ang) * len / 2),
                new PointF(tip.X + MathF.Cos(ang + 2.5f) * len, tip.Y + MathF.Sin(ang + 2.5f) * len),
                new PointF(tip.X + MathF.Cos(ang - 2.5f) * len, tip.Y + MathF.Sin(ang - 2.5f) * len),
            };
            using var b = new SolidBrush(color);
            g.FillPolygon(b, arrow);
        }
        else
        {
            using var path = RoundedRect(w.Label, 6 * s);
            using var bg = new SolidBrush(Color.FromArgb(235, 36, 38, 46));
            using var border = new Pen(selected ? SelectColor : color, 1.2f * s);
            g.FillPath(bg, path);
            g.DrawPath(border, path);
            TextRenderer.DrawText(g, w.LabelText, ZoomFont, Rectangle.Round(w.Label), TextColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    private void DrawNode(Graphics g, Node n, long now)
    {
        float s = S;
        var status = StatusOf(n);
        var accent = status.State switch
        {
            DeviceState.Offline => OfflineAccent,
            DeviceState.Error => ErrorAccent,
            _ => Theme.Parse(DeviceStyles.ColorOf(_engine.Config, _engine.StyleKey(n.Key))),
        };
        var rect = n.Rect;
        bool selected = ReferenceEquals(n, _selectedNode);

        // shadow
        using (var shadowPath = RoundedRect(new RectangleF(rect.X + 3 * s, rect.Y + 4 * s, rect.Width, rect.Height), 8 * s))
        using (var shadow = new SolidBrush(Color.FromArgb(70, 0, 0, 0)))
            g.FillPath(shadow, shadowPath);

        using (var path = RoundedRect(rect, 8 * s))
        {
            using var body = new SolidBrush(NodeBody);
            g.FillPath(body, path);

            var header = new RectangleF(rect.X, rect.Y, rect.Width, HeaderH * s);
            var oldClip = g.Clip;
            g.SetClip(path);
            using (var hb = new SolidBrush(accent)) g.FillRectangle(hb, header);
            g.Clip = oldClip;

            using var border = new Pen(selected ? SelectColor : Color.FromArgb(70, 74, 86), (selected ? 2.2f : 1f) * s);
            g.DrawPath(border, path);

            // icon in the header, on the side away from the port
            float ic = (HeaderH - 6) * s;
            var iconBox = n.IsInput
                ? new RectangleF(rect.X + 7 * s, rect.Y + 3 * s, ic, ic)
                : new RectangleF(rect.Right - 7 * s - ic, rect.Y + 3 * s, ic, ic);
            using (var iconBg = new SolidBrush(Color.FromArgb(50, 0, 0, 0)))
            using (var iconPath = DeviceIcons.RoundedRect(iconBox, 4 * s))
                g.FillPath(iconBg, iconPath);
            float inset = ic * 0.18f;
            DeviceIcons.Draw(g, DeviceStyles.KindOf(_engine.Config, _engine.StyleKey(n.Key)), RectangleF.Inflate(iconBox, -inset, -inset), Theme.OnColor(accent));

            var title = _engine.Config.NameOf(n.Key);
            var titleRect = Rectangle.Round(n.IsInput
                ? new RectangleF(iconBox.Right + 6 * s, rect.Y, rect.Right - iconBox.Right - 14 * s, HeaderH * s)
                : new RectangleF(rect.X + 10 * s, rect.Y, iconBox.Left - rect.X - 16 * s, HeaderH * s));
            using var bold = new Font(ZoomFont, FontStyle.Bold);
            TextRenderer.DrawText(g, title, bold, titleRect, Theme.OnColor(accent),
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                (n.IsInput ? TextFormatFlags.Left : TextFormatFlags.Right));

            // With a nickname, show the real Windows port too, so it is always clear which port this is.
            string role = _engine.Config.AliasOf(n.Key) != null
                ? (n.IsInput ? "IN ▸ " : "OUT ◂ ") + n.Device
                : n.IsInput ? "IN ▸ plays into the hub" : "OUT ◂ receives from the hub";
            string state = status.State switch
            {
                DeviceState.Offline => "not plugged in",
                DeviceState.Error => status.Error?.StartsWith("sending failed") == true ? status.Error : "busy — used by another program?",
                DeviceState.Idle => "connected",
                _ => "connected · open",
            };
            var subRect = Rectangle.Round(new RectangleF(rect.X + 12 * s, rect.Y + HeaderH * s, rect.Width - 24 * s, (NodeH - HeaderH) * s));
            TextRenderer.DrawText(g, role + "\n" + state, ZoomFont, subRect,
                status.State is DeviceState.Error ? Color.FromArgb(255, 150, 150) : SubTextColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                (n.IsInput ? TextFormatFlags.Left : TextFormatFlags.Right));
        }

        // port
        bool flashing = IsFlashing(n, now);
        bool target = ReferenceEquals(n, _wireTarget) || ReferenceEquals(n, _wireFrom);
        float r = PortR * s * (target ? 1.3f : 1f);
        var portRect = new RectangleF(n.Port.X - r, n.Port.Y - r, 2 * r, 2 * r);
        using (var pb = new SolidBrush(flashing ? WireActive : accent)) g.FillEllipse(pb, portRect);
        using (var pp = new Pen(Color.White, 1.8f * s)) g.DrawEllipse(pp, portRect);
    }

    private void DrawHint(Graphics g, string text)
    {
        var rect = new Rectangle(40, 40, Math.Max(100, Width - 80), Math.Max(100, Height - 80));
        using var big = new Font(Font.FontFamily, Font.Size * 1.15f);
        TextRenderer.DrawText(g, text, big, rect, SubTextColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    // ------------------------------------------------------------ hit testing

    private Node? PortAt(PointF p)
    {
        float r = PortR * S * 1.8f;
        for (int i = _nodes.Count - 1; i >= 0; i--)
        {
            var n = _nodes[i];
            float dx = p.X - n.Port.X, dy = p.Y - n.Port.Y;
            if (dx * dx + dy * dy <= r * r) return n;
        }
        return null;
    }

    private Node? NodeAt(PointF p)
    {
        for (int i = _nodes.Count - 1; i >= 0; i--)
            if (_nodes[i].Rect.Contains(p)) return _nodes[i];
        return null;
    }

    private Wire? WireAt(PointF p)
    {
        float tolerance = 6 * S;
        Wire? best = null;
        float bestDist = tolerance;
        foreach (var w in _wires)
        {
            if (w.LabelText.Length > 0 && w.Label.Contains(p)) return w;
            for (int i = 1; i < w.Points.Length; i++)
            {
                float d = DistanceToSegment(p, w.Points[i - 1], w.Points[i]);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = w;
                }
            }
        }
        return best;
    }

    private static float DistanceToSegment(PointF p, PointF a, PointF b)
    {
        float vx = b.X - a.X, vy = b.Y - a.Y;
        float len2 = vx * vx + vy * vy;
        float t = len2 == 0 ? 0 : Math.Clamp(((p.X - a.X) * vx + (p.Y - a.Y) * vy) / len2, 0, 1);
        float cx = a.X + t * vx - p.X, cy = a.Y + t * vy - p.Y;
        return MathF.Sqrt(cx * cx + cy * cy);
    }

    // ------------------------------------------------------------ mouse & keyboard

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();

        var port = PortAt(e.Location);
        var node = port == null ? NodeAt(e.Location) : null;
        var wire = port == null && node == null ? WireAt(e.Location) : null;

        _selectedNode = port ?? node;
        _selectedRoute = wire?.Route;

        if (e.Button == MouseButtons.Left)
        {
            if (port != null)
            {
                _wireFrom = port;
                _wireEnd = e.Location;
            }
            else if (node != null)
            {
                _dragNode = node;
                _dragMoved = false;
                _dragOffset = new SizeF(e.X - node.Rect.X, e.Y - node.Rect.Y);
                _nodes.Remove(node);
                _nodes.Add(node); // bring to front
            }
            else if (wire == null)
            {
                _panning = true;
                _panStart = e.Location;
                _panOrigin = _pan;
                Cursor = Cursors.SizeAll;
            }
        }
        else if (e.Button == MouseButtons.Right)
        {
            if (wire != null) ShowWireMenu(wire.Route, e.Location);
            else if ((port ?? node) is { } n) ShowNodeMenu(n, e.Location);
            else ShowBoardMenu(e.Location);
        }
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_wireFrom != null)
        {
            _wireEnd = e.Location;
            var t = PortAt(e.Location) ?? NodeAt(e.Location);
            _wireTarget = t != null && t.IsInput != _wireFrom.IsInput ? t : null;
            Invalidate();
            return;
        }
        if (_dragNode != null)
        {
            float x = Math.Max(0, SnapTo((e.X - _dragOffset.Width - _pan.X) / S));
            float y = Math.Max(0, SnapTo((e.Y - _dragOffset.Height - _pan.Y) / S));
            var pos = _engine.Config.Board[_dragNode.Key];
            if (pos.X != x || pos.Y != y)
            {
                pos.X = x;
                pos.Y = y;
                _dragMoved = true;
                Relayout();
            }
            return;
        }
        if (_panning)
        {
            _pan = new PointF(_panOrigin.X + e.X - _panStart.X, _panOrigin.Y + e.Y - _panStart.Y);
            Relayout();
            return;
        }

        // hover feedback
        string? tip = null;
        if (PortAt(e.Location) is { } port)
        {
            Cursor = Cursors.Cross;
            tip = port.IsInput ? "Drag from here to an output to send this device's MIDI there."
                               : "Drag from here to an input to receive its MIDI.";
        }
        else if (NodeAt(e.Location) is { } node)
        {
            Cursor = Cursors.SizeAll;
            tip = (node.IsInput ? "Input port: " : "Output port: ") + node.Device +
                  (node.IsInput ? "\nFlashes green when this port receives MIDI." : "\nRight-click → Send test note to hear where it goes.");
        }
        else if (WireAt(e.Location) is { } wire)
        {
            Cursor = Cursors.Hand;
            var r = wire.Route;
            tip = $"{_engine.Config.InputName(r.Input)} → {_engine.Config.OutputName(r.Output)}\n" +
                  (r.Name.Length > 0 ? r.Name + ": " : "") + r.Describe() + (r.Enabled ? "" : "\n(switched off)") +
                  "\nDouble-click to edit · Delete to remove · right-click for more";
        }
        else Cursor = Cursors.Default;

        if (tip != _lastTip)
        {
            _lastTip = tip;
            _tip.SetToolTip(this, tip);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_wireFrom != null)
        {
            var target = _wireTarget;
            var from = _wireFrom;
            _wireFrom = null;
            _wireTarget = null;
            if (target != null)
            {
                var input = from.IsInput ? from : target;
                var output = from.IsInput ? target : from;
                Connect(input.Device, output.Device);
            }
            Invalidate();
        }
        if (_dragNode != null)
        {
            _dragNode = null;
            if (_dragMoved) BoardChanged?.Invoke();
        }
        if (_panning)
        {
            _panning = false;
            Cursor = Cursors.Default;
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left) return;
        if (PortAt(e.Location) != null) return;
        if (NodeAt(e.Location) is { } node) RenameRequested?.Invoke(node.Key);
        else if (WireAt(e.Location) is { } wire) EditRouteRequested?.Invoke(wire.Route);
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Delete or Keys.Back || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Delete or Keys.Back)
        {
            if (_selectedRoute != null) RemoveRoute(_selectedRoute);
            else if (_selectedNode != null) RemoveFromBoard(_selectedNode);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Enter && _selectedRoute != null)
        {
            EditRouteRequested?.Invoke(_selectedRoute);
        }
    }

    // ------------------------------------------------------------ drag & drop from the palette

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        e.Effect = e.Data?.GetDataPresent(DragFormat) == true ? DragDropEffects.Copy : DragDropEffects.None;
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        e.Effect = e.Data?.GetDataPresent(DragFormat) == true ? DragDropEffects.Copy : DragDropEffects.None;
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        if (e.Data?.GetData(DragFormat) is not string payload) return;
        // One board key, or several separated by newlines (a device card carries its input and its output).
        var keys = payload.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var at = PointToClient(new Point(e.X, e.Y));
        for (int i = 0; i < keys.Length; i++)
            PlaceDevice(keys[i], new Point(at.X + (int)(i * (NodeW + 60) * S), at.Y));
        Focus();
    }

    // ------------------------------------------------------------ actions

    private void Connect(string input, string output)
    {
        var existing = _engine.Config.Routes.Where(r => r.Input == input && r.Output == output).ToList();
        if (existing.Count > 0)
        {
            // Already connected: switch it back on if it was off, and select it.
            existing.ForEach(r => r.Enabled = true);
            _selectedRoute = existing[0];
        }
        else
        {
            var route = new Route { Input = input, Output = output };
            _engine.Config.Routes.Add(route);
            _selectedRoute = route;
        }
        _selectedNode = null;
        RoutesChanged?.Invoke();
    }

    private void RemoveRoute(Route route)
    {
        _engine.Config.Routes.Remove(route);
        if (ReferenceEquals(_selectedRoute, route)) _selectedRoute = null;
        RoutesChanged?.Invoke();
    }

    private void RemoveFromBoard(Node node)
    {
        var routes = _engine.Config.Routes.Where(r => node.IsInput ? r.Input == node.Device : r.Output == node.Device).ToList();
        if (routes.Count > 0 &&
            MessageBox.Show(FindForm(),
                $"Take \"{_engine.Config.NameOf(node.Key)}\" off the board?\nIts {routes.Count} connection(s) will be removed too.",
                "Remove from board", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            return;

        routes.ForEach(r => _engine.Config.Routes.Remove(r));
        _engine.Config.Board.Remove(node.Key);
        _selectedNode = null;
        Rebuild();
        if (routes.Count > 0) RoutesChanged?.Invoke();
        else BoardChanged?.Invoke();
    }

    private void ShowWireMenu(Route route, Point at)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripLabel($"{_engine.Config.InputName(route.Input)} → {_engine.Config.OutputName(route.Output)}")
        {
            Font = new Font(Font, FontStyle.Bold),
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Settings (channels, split, transpose, filters)…", null, (_, _) => EditRouteRequested?.Invoke(route));
        menu.Items.Add(route.Enabled ? "Switch off" : "Switch on", null, (_, _) =>
        {
            route.Enabled = !route.Enabled;
            RoutesChanged?.Invoke();
        });
        menu.Items.Add("Add another route between these (e.g. second split zone)…", null,
            (_, _) => AddRouteRequested?.Invoke(route.Input, route.Output));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Delete connection", null, (_, _) => RemoveRoute(route));
        menu.Show(this, at);
    }

    private void ShowNodeMenu(Node node, Point at)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripLabel(node.Device) { Font = new Font(Font, FontStyle.Bold) });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Rename (nickname)…", null, (_, _) => RenameRequested?.Invoke(node.Key));
        menu.Items.Add("Colour && icon…", null, (_, _) => StyleRequested?.Invoke(_engine.StyleKey(node.Key)));
        if (!node.IsInput)
        {
            menu.Items.Add("Send test note (middle C, channel 1)", null, (_, _) => TestNoteRequested?.Invoke(node.Device, 1));
            var onChannel = new ToolStripMenuItem("Send test note on channel");
            for (int ch = 1; ch <= 16; ch++)
            {
                int c = ch;
                onChannel.DropDownItems.Add($"Channel {c}", null, (_, _) => TestNoteRequested?.Invoke(node.Device, c));
            }
            menu.Items.Add(onChannel);
            // On a FLOW 8, CC 7/11 are faders and compressors: "reset" would set them all to maximum.
            if (!Core.Flow8.IsFlow8(node.Device))
                menu.Items.Add("Reset volume && controllers (all channels)", null, (_, _) => ResetControllersRequested?.Invoke(node.Device));
        }
        if (Core.Flow8.IsFlow8(node.Device))
        {
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Open FLOW 8 mixer…", null, (_, _) => Flow8Requested?.Invoke(node.IsInput ? null : node.Device))
            {
                Font = new Font(Font, FontStyle.Bold),
            });
        }

        var others = _nodes.Where(n => n.IsInput != node.IsInput).ToList();
        if (others.Count > 0)
        {
            var connect = new ToolStripMenuItem(node.IsInput ? "Connect to" : "Receive from");
            foreach (var other in others)
            {
                var o = other;
                connect.DropDownItems.Add(_engine.Config.NameOf(o.Key), null, (_, _) =>
                {
                    if (node.IsInput) Connect(node.Device, o.Device);
                    else Connect(o.Device, node.Device);
                });
            }
            menu.Items.Add(connect);
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Remove from board", null, (_, _) => RemoveFromBoard(node));
        menu.Show(this, at);
    }

    private void ShowBoardMenu(Point at)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Arrange blocks automatically", null, (_, _) => ArrangeAutomatically());
        menu.Items.Add("Put every connected device on the board", null, (_, _) =>
        {
            foreach (var d in _engine.AvailableInputs) EnsureOnBoard(BoardKeys.Input(d.Name));
            foreach (var d in _engine.AvailableOutputs) EnsureOnBoard(BoardKeys.Output(d.Name));
            Rebuild();
            BoardChanged?.Invoke();
        });
        menu.Items.Add("Fit everything in view", null, (_, _) => FitAll());
        menu.Items.Add("Zoom 100%", null, (_, _) => SetZoom(1f));
        menu.Show(this, at);
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        _zoomFont?.Dispose();
        _zoomFont = null;
        Relayout();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Relayout();
    }
}
