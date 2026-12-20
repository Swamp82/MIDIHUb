using System.Runtime.InteropServices;

namespace MidiHub.UI;

/// <summary>The app's dark colour scheme and helpers that apply it to standard WinForms controls.</summary>
internal static class Theme
{
    public static readonly Color Background = Color.FromArgb(22, 23, 28);
    public static readonly Color Surface = Color.FromArgb(31, 33, 40);
    public static readonly Color Surface2 = Color.FromArgb(40, 43, 52);
    public static readonly Color SurfaceHover = Color.FromArgb(50, 54, 66);
    public static readonly Color Border = Color.FromArgb(56, 60, 74);
    public static readonly Color Text = Color.FromArgb(234, 236, 242);
    public static readonly Color SubText = Color.FromArgb(148, 154, 170);
    public static readonly Color Accent = Color.FromArgb(79, 140, 255);
    public static readonly Color Online = Color.FromArgb(76, 195, 106);
    public static readonly Color Activity = Color.FromArgb(130, 240, 140);
    public static readonly Color Offline = Color.FromArgb(96, 100, 112);
    public static readonly Color Error = Color.FromArgb(229, 72, 77);
    public static readonly Color Danger = Color.FromArgb(200, 45, 50);

    /// <summary>"#RRGGBB" → colour; anything else gives neutral grey instead of throwing (e.g. a hand-edited config).</summary>
    public static Color Parse(string? hex) =>
        Core.DeviceStyles.IsHexColor(hex)
            ? Color.FromArgb(Convert.ToInt32(hex!.Substring(1, 2), 16), Convert.ToInt32(hex.Substring(3, 2), 16), Convert.ToInt32(hex.Substring(5, 2), 16))
            : Offline;

    /// <summary>Readable text colour on top of <paramref name="bg"/>: near-black on light colours, white otherwise.</summary>
    public static Color OnColor(Color bg) =>
        (0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B) > 170 ? Color.FromArgb(24, 26, 32) : Color.White;

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    /// <summary>Dark title bar (Windows 10 2004+ / 11). Ignored on older systems.</summary>
    public static void DarkTitleBar(Form form)
    {
        form.HandleCreated += (_, _) =>
        {
            try
            {
                int on = 1;
                if (DwmSetWindowAttribute(form.Handle, 20, ref on, sizeof(int)) != 0)
                    DwmSetWindowAttribute(form.Handle, 19, ref on, sizeof(int));
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        };
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>Colours a whole dialog and everything in it.</summary>
    public static void Apply(Control root)
    {
        if (root is Form f)
        {
            DarkTitleBar(f);
            f.BackColor = Background;
            f.ForeColor = Text;
        }
        foreach (Control c in root.Controls) ApplyOne(c);
    }

    private static void ApplyOne(Control c)
    {
        switch (c)
        {
            case Button b:
                StyleButton(b);
                break;
            case TextBox or NumericUpDown or ComboBox or ListBox:
                c.BackColor = Surface2;
                c.ForeColor = Text;
                if (c is TextBox tb) tb.BorderStyle = BorderStyle.FixedSingle;
                if (c is ComboBox cb) cb.FlatStyle = FlatStyle.Flat;
                break;
            case CheckBox or RadioButton:
                c.ForeColor = Text;
                ((ButtonBase)c).FlatStyle = FlatStyle.Flat;
                break;
            case Label l:
                if (l.ForeColor == SystemColors.GrayText) l.ForeColor = SubText;
                else if (l.ForeColor == SystemColors.ControlText) l.ForeColor = Text;
                break;
            case GroupBox g:
                g.ForeColor = SubText;
                break;
            case ToolStrip:
                break;
            default:
                if (c.BackColor == SystemColors.Control || c.BackColor == SystemColors.Window) c.BackColor = Background;
                c.ForeColor = Text;
                break;
        }
        foreach (Control child in c.Controls) ApplyOne(child);
    }

    public static void StyleButton(Button b, Color? back = null)
    {
        var bg = back ?? Surface2;
        b.FlatStyle = FlatStyle.Flat;
        b.BackColor = bg;
        b.ForeColor = Text;
        b.FlatAppearance.BorderColor = back == null ? Border : bg;
        b.FlatAppearance.MouseOverBackColor = Mix(bg, Color.White, 0.10f);
        b.FlatAppearance.MouseDownBackColor = Mix(bg, Color.White, 0.18f);
        b.Cursor = Cursors.Hand;
        b.Padding = new Padding(8, 2, 8, 2);
    }

    /// <summary>A titled section: a small uppercase caption above the content (replaces GroupBox).</summary>
    public static Panel Section(string title, Padding? padding = null)
    {
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Background, Padding = padding ?? new Padding(10, 6, 10, 8) };
        var caption = new Label
        {
            Name = "caption",
            Text = title.ToUpperInvariant(),
            Dock = DockStyle.Top,
            AutoSize = false,
            Height = 24,
            ForeColor = SubText,
            Font = new Font(Control.DefaultFont.FontFamily, 8.25f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
        };
        panel.Controls.Add(caption);
        // Keep the caption the top-most docked control whatever is added to the section later.
        panel.ControlAdded += (_, _) => caption.SendToBack();
        return panel;
    }
}

/// <summary>Dark colours for every menu, toolbar, context menu and status bar in the app.</summary>
internal sealed class DarkToolStripRenderer : ToolStripProfessionalRenderer
{
    public DarkToolStripRenderer() : base(new DarkColors()) => RoundedEdges = false;

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (e.Item.ForeColor == SystemColors.ControlText || e.Item.ForeColor == Control.DefaultForeColor)
            e.TextColor = e.Item.Enabled ? Theme.Text : Theme.SubText;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = Theme.SubText;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
    {
        // Buttons with their own colour (PANIC) keep it, slightly lighter on hover.
        if (e.Item.BackColor != Control.DefaultBackColor && e.Item.BackColor != SystemColors.Control && e.Item.BackColor != Theme.Surface)
        {
            var bg = e.Item.Selected ? Theme.Mix(e.Item.BackColor, Color.White, 0.12f) : e.Item.BackColor;
            using var b = new SolidBrush(bg);
            e.Graphics.FillRectangle(b, new Rectangle(Point.Empty, e.Item.Size));
            return;
        }
        base.OnRenderButtonBackground(e);
    }

    private sealed class DarkColors : ProfessionalColorTable
    {
        public DarkColors() => UseSystemColors = false;
        public override Color ToolStripGradientBegin => Theme.Surface;
        public override Color ToolStripGradientMiddle => Theme.Surface;
        public override Color ToolStripGradientEnd => Theme.Surface;
        public override Color ToolStripBorder => Theme.Surface;
        public override Color MenuStripGradientBegin => Theme.Surface;
        public override Color MenuStripGradientEnd => Theme.Surface;
        public override Color StatusStripGradientBegin => Theme.Surface;
        public override Color StatusStripGradientEnd => Theme.Surface;
        public override Color ToolStripDropDownBackground => Theme.Surface2;
        public override Color ImageMarginGradientBegin => Theme.Surface2;
        public override Color ImageMarginGradientMiddle => Theme.Surface2;
        public override Color ImageMarginGradientEnd => Theme.Surface2;
        public override Color MenuBorder => Theme.Border;
        public override Color MenuItemBorder => Theme.SurfaceHover;
        public override Color MenuItemSelected => Theme.SurfaceHover;
        public override Color MenuItemSelectedGradientBegin => Theme.SurfaceHover;
        public override Color MenuItemSelectedGradientEnd => Theme.SurfaceHover;
        public override Color MenuItemPressedGradientBegin => Theme.Surface2;
        public override Color MenuItemPressedGradientMiddle => Theme.Surface2;
        public override Color MenuItemPressedGradientEnd => Theme.Surface2;
        public override Color ButtonSelectedHighlight => Theme.SurfaceHover;
        public override Color ButtonSelectedGradientBegin => Theme.SurfaceHover;
        public override Color ButtonSelectedGradientMiddle => Theme.SurfaceHover;
        public override Color ButtonSelectedGradientEnd => Theme.SurfaceHover;
        public override Color ButtonSelectedBorder => Theme.SurfaceHover;
        public override Color ButtonPressedGradientBegin => Theme.Border;
        public override Color ButtonPressedGradientMiddle => Theme.Border;
        public override Color ButtonPressedGradientEnd => Theme.Border;
        public override Color ButtonCheckedGradientBegin => Theme.Border;
        public override Color ButtonCheckedGradientMiddle => Theme.Border;
        public override Color ButtonCheckedGradientEnd => Theme.Border;
        public override Color SeparatorDark => Theme.Border;
        public override Color SeparatorLight => Theme.Border;
        public override Color CheckBackground => Theme.Accent;
        public override Color CheckSelectedBackground => Theme.Accent;
        public override Color CheckPressedBackground => Theme.Accent;
    }
}
