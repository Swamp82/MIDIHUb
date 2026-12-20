using System.Drawing.Drawing2D;

namespace MidiHub.UI;

/// <summary>
/// A compact value control for mixer parameters: drag, mouse wheel (Shift = ×5) or arrow keys change it;
/// double-click returns it to <see cref="Default"/>. A value that was never set is drawn dimmed with "—".
/// </summary>
internal sealed class ParamBar : Control
{
    private int _value;
    private bool _dragging;

    public ParamBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                 | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        Font = new Font(DefaultFont.FontFamily, 8f);
        BackColor = Theme.Surface;
    }

    public string Label { get; set; } = "";
    public int Minimum { get; set; }
    public int Maximum { get; set; } = 127;
    public int Default { get; set; }

    /// <summary>Fill from <see cref="Default"/> instead of from the minimum (EQ, pan).</summary>
    public bool Bipolar { get; set; }

    public bool Vertical { get; set; }

    /// <summary>Shows the value but can't be changed (e.g. a FLOW 8 control that can't be sent over Bluetooth).</summary>
    public bool ReadOnly
    {
        get => _readOnly;
        set
        {
            _readOnly = value;
            Cursor = value ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }
    }

    private bool _readOnly;

    /// <summary>False until the value was set by the user or restored from settings.</summary>
    public bool Known { get; private set; }

    public Func<int, string> Format { get; set; } = v => v.ToString();
    public Color BarColor { get; set; } = Theme.Accent;

    public int Value => _value;

    /// <summary>Raised when the user changes the value.</summary>
    public event Action<ParamBar>? Changed;

    public void SetValue(int value, bool known)
    {
        _value = Math.Clamp(value, Minimum, Maximum);
        Known = known;
        Invalidate();
    }

    private void Change(int value)
    {
        value = Math.Clamp(value, Minimum, Maximum);
        if (value == _value && Known) return;
        _value = value;
        Known = true;
        Invalidate();
        Changed?.Invoke(this);
    }

    private Rectangle BarRect => Vertical
        ? new Rectangle(0, 16, Width - 1, Height - 33)
        : new Rectangle(0, 0, Width - 1, Height - 1);

    private int ValueAt(Point p)
    {
        var r = BarRect;
        double t = Vertical
            ? 1 - (p.Y - r.Top) / (double)Math.Max(1, r.Height)
            : (p.X - r.Left) / (double)Math.Max(1, r.Width);
        return Minimum + (int)Math.Round(Math.Clamp(t, 0, 1) * (Maximum - Minimum));
    }

    private float Fraction(int v) => (v - Minimum) / (float)Math.Max(1, Maximum - Minimum);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Enabled || _readOnly || e.Button != MouseButtons.Left) return;
        Focus();
        _dragging = true;
        Change(ValueAt(e.Location));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging) Change(ValueAt(e.Location));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _dragging = false;
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (Enabled && !_readOnly && e.Button == MouseButtons.Left) Change(Default);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!Enabled || _readOnly) return;
        int step = (ModifierKeys & Keys.Shift) != 0 ? 5 : 1;
        Change(_value + Math.Sign(e.Delta) * step);
        if (e is HandledMouseEventArgs h) h.Handled = true; // don't also scroll the page
    }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Up or Keys.Down or Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Enabled || _readOnly) return;
        int step = e.Shift ? 5 : 1;
        switch (e.KeyCode)
        {
            case Keys.Up or Keys.Right: Change(_value + step); break;
            case Keys.Down or Keys.Left: Change(_value - step); break;
            case Keys.PageUp: Change(_value + 16); break;
            case Keys.PageDown: Change(_value - 16); break;
            case Keys.Home: Change(Default); break;
            default: return;
        }
        e.Handled = true;
    }

    protected override void OnEnter(EventArgs e) { base.OnEnter(e); Invalidate(); }
    protected override void OnLeave(EventArgs e) { base.OnLeave(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        var r = BarRect;

        using (var bg = new SolidBrush(Theme.Surface2)) g.FillRectangle(bg, r);

        string valueText = !Enabled ? "—" : Known ? Format(_value) : "—";
        if (Enabled)
        {
            float from = Bipolar ? Fraction(Default) : 0f;
            float to = Fraction(_value);
            var color = !Known ? Theme.Mix(BarColor, Theme.Surface2, 0.72f)
                : _readOnly ? Theme.Mix(BarColor, Theme.Surface2, 0.45f) : BarColor;
            using var fill = new SolidBrush(color);
            if (Vertical)
            {
                float y1 = r.Bottom - from * r.Height, y2 = r.Bottom - to * r.Height;
                g.FillRectangle(fill, r.Left + 1, Math.Min(y1, y2), r.Width - 1, Math.Max(2, Math.Abs(y1 - y2)));
            }
            else
            {
                float x1 = r.Left + from * r.Width, x2 = r.Left + to * r.Width;
                g.FillRectangle(fill, Math.Min(x1, x2), r.Top + 1, Math.Max(2, Math.Abs(x1 - x2)), r.Height - 1);
            }
        }

        using (var border = new Pen(Focused ? Theme.Accent : Theme.Border)) g.DrawRectangle(border, r);

        var textColor = Enabled ? Theme.Text : Theme.Offline;
        var subColor = Enabled ? Theme.SubText : Theme.Offline;
        if (Vertical)
        {
            var center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            TextRenderer.DrawText(g, valueText, Font, new Rectangle(-6, 0, Width + 12, 16), textColor, center);
            TextRenderer.DrawText(g, Label, Font, new Rectangle(-6, Height - 16, Width + 12, 16), subColor, center);
        }
        else
        {
            var inner = Rectangle.Inflate(r, -6, 0);
            TextRenderer.DrawText(g, Label, Font, inner, subColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, valueText, Font, inner, textColor,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}
