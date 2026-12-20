using MidiHub.Core;

namespace MidiHub.UI;

/// <summary>Pick a colour and an icon for a device.</summary>
internal sealed class DeviceStyleDialog : Form
{
    private readonly HubConfig _config;
    private readonly string _styleKey;
    private readonly string _device;
    private string? _color;
    private DeviceKind _icon;
    private readonly Panel _preview = new() { Height = 64, Dock = DockStyle.Top };
    private readonly FlowLayoutPanel _swatches = new() { AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(0, 4, 0, 8) };
    private readonly FlowLayoutPanel _icons = new() { AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(0, 4, 0, 8), MaximumSize = new Size(470, 0) };

    public string? ChosenColor => _color;
    public DeviceKind ChosenIcon => _icon;

    /// <param name="styleKey">A device name, or a board key for a port whose name is ambiguous.</param>
    public DeviceStyleDialog(HubConfig config, string styleKey)
    {
        _config = config;
        _styleKey = styleKey;
        _device = DeviceStyles.DeviceOf(styleKey);
        var style = DeviceStyles.Of(config, styleKey);
        _color = style.Color;
        _icon = style.Icon;

        Text = "Colour && icon";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);
        Font = SystemFonts.MessageBoxFont ?? Control.DefaultFont;

        _preview.Paint += PaintPreview;
        _preview.Width = 470;

        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(90, 30) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(90, 30) };
        var reset = new Button { Text = "Reset to automatic", AutoSize = true, MinimumSize = new Size(0, 30) };
        reset.Click += (_, _) => { _color = null; _icon = DeviceKind.Auto; RefreshAll(); };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(0, 8, 0, 0) };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        buttons.Controls.Add(reset);

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        layout.Controls.Add(_preview);
        layout.Controls.Add(Caption("Colour"));
        layout.Controls.Add(_swatches);
        layout.Controls.Add(Caption("Icon"));
        layout.Controls.Add(_icons);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;

        BuildSwatches();
        BuildIcons();
        Theme.Apply(this);
        Theme.StyleButton(ok, Theme.Accent);
    }

    private static Label Caption(string text) => new()
    {
        Text = text.ToUpperInvariant(),
        AutoSize = true,
        ForeColor = Theme.SubText,
        Font = new Font(Control.DefaultFont.FontFamily, 8.25f, FontStyle.Bold),
        Padding = new Padding(0, 10, 0, 0),
    };

    private Color CurrentColor => Theme.Parse(_color ?? DeviceStyles.ColorOf(new HubConfig(), _styleKey));

    private DeviceKind CurrentKind => _icon != DeviceKind.Auto ? _icon : DeviceStyles.Guess(_device);

    private void BuildSwatches()
    {
        foreach (var hex in DeviceStyles.Palette)
        {
            var sw = new Swatch(Theme.Parse(hex)) { Tag = hex };
            sw.Click += (_, _) => { _color = hex; RefreshAll(); };
            _swatches.Controls.Add(sw);
        }
        var custom = new Button { Text = "Custom…", AutoSize = true, MinimumSize = new Size(0, 32), Margin = new Padding(6, 3, 3, 3) };
        custom.Click += (_, _) =>
        {
            using var dlg = new ColorDialog { Color = CurrentColor, FullOpen = true };
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                _color = Theme.ToHex(dlg.Color);
                RefreshAll();
            }
        };
        _swatches.Controls.Add(custom);
    }

    private void BuildIcons()
    {
        foreach (var kind in new[] { DeviceKind.Auto }.Concat(DeviceIcons.Choices))
        {
            var tile = new IconTile(kind, () => CurrentColor);
            tile.Click += (_, _) => { _icon = kind; RefreshAll(); };
            _icons.Controls.Add(tile);
        }
        RefreshAll();
    }

    private void RefreshAll()
    {
        foreach (Control c in _swatches.Controls)
            if (c is Swatch s) s.Selected = string.Equals(s.Tag as string, _color, StringComparison.OrdinalIgnoreCase);
        foreach (Control c in _icons.Controls)
            if (c is IconTile t) { t.Selected = t.Kind == _icon; t.Invalidate(); }
        _swatches.Invalidate(true);
        _preview.Invalidate();
    }

    private void PaintPreview(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        var card = new RectangleF(0, 4 * s, _preview.Width - 1, _preview.Height - 8 * s);
        using (var path = DeviceIcons.RoundedRect(card, 10 * s))
        using (var b = new SolidBrush(Theme.Surface2))
            g.FillPath(b, path);
        var color = CurrentColor;
        using (var stripe = new SolidBrush(color)) g.FillRectangle(stripe, card.X, card.Y + 10 * s, 4 * s, card.Height - 20 * s);
        float icon = card.Height - 16 * s;
        DeviceIcons.DrawBadge(g, CurrentKind, new RectangleF(card.X + 14 * s, card.Y + 8 * s, icon, icon), color);
        using var bold = new Font(Font.FontFamily, Font.Size * 1.1f, FontStyle.Bold);
        var title = BoardKeys.IsKey(_styleKey)
            ? (_config.AliasOf(_styleKey) ?? _device) + (BoardKeys.IsInput(_styleKey) ? "  (IN)" : "  (OUT)")
            : _config.AliasOf(BoardKeys.Input(_device)) ?? _config.AliasOf(BoardKeys.Output(_device)) ?? _device;
        TextRenderer.DrawText(g, title, bold,
            new Point((int)(card.X + 26 * s + icon), (int)(card.Y + 10 * s)), Theme.Text);
        TextRenderer.DrawText(g, DeviceIcons.Label(CurrentKind) + (_icon == DeviceKind.Auto ? "  (automatic)" : ""), Font,
            new Point((int)(card.X + 26 * s + icon), (int)(card.Y + 32 * s)), Theme.SubText);
    }

    private sealed class Swatch : Control
    {
        private readonly Color _c;
        public bool Selected;

        public Swatch(Color c)
        {
            _c = c;
            Size = new Size(32, 32);
            Margin = new Padding(3);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Theme.Background;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var r = new RectangleF(3, 3, Width - 7, Height - 7);
            using (var b = new SolidBrush(_c)) e.Graphics.FillEllipse(b, r);
            if (Selected)
            {
                using var p = new Pen(Color.White, 2.5f);
                e.Graphics.DrawEllipse(p, r);
            }
        }
    }

    private sealed class IconTile : Control
    {
        public readonly DeviceKind Kind;
        private readonly Func<Color> _color;
        public bool Selected;
        private bool _hover;

        public IconTile(DeviceKind kind, Func<Color> color)
        {
            Kind = kind;
            _color = color;
            Size = new Size(86, 78);
            Margin = new Padding(3);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            BackColor = Theme.Background;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            using (var path = DeviceIcons.RoundedRect(r, 8))
            {
                using var b = new SolidBrush(Selected ? Theme.SurfaceHover : _hover ? Theme.Surface2 : Theme.Surface);
                g.FillPath(b, path);
                if (Selected)
                {
                    using var p = new Pen(Theme.Accent, 2);
                    g.DrawPath(p, path);
                }
            }
            float icon = Height * 0.42f;
            var box = new RectangleF((Width - icon) / 2, 8, icon, icon);
            if (Kind == DeviceKind.Auto)
            {
                using var big = new Font(Font.FontFamily, icon * 0.4f, FontStyle.Bold, GraphicsUnit.Pixel);
                TextRenderer.DrawText(g, "A", big, Rectangle.Round(box), Theme.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            else
            {
                DeviceIcons.DrawBadge(g, Kind, box, _color());
            }
            TextRenderer.DrawText(g, Kind == DeviceKind.Auto ? "Automatic" : DeviceIcons.Label(Kind).Split(' ')[0], Font,
                new Rectangle(0, (int)box.Bottom + 4, Width, Height - (int)box.Bottom - 6), Theme.SubText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.EndEllipsis);
        }
    }
}
