using System.Drawing.Drawing2D;
using MidiHub.Core;

namespace MidiHub.UI;

/// <summary>Small line icons for device kinds, drawn with GDI+ so they stay sharp at every zoom level.</summary>
internal static class DeviceIcons
{
    public static readonly DeviceKind[] Choices =
    {
        DeviceKind.Keyboard, DeviceKind.Pads, DeviceKind.Synth, DeviceKind.Drums, DeviceKind.Controller,
        DeviceKind.Wireless, DeviceKind.Interface, DeviceKind.Computer, DeviceKind.Generic,
    };

    public static string Label(DeviceKind k) => k switch
    {
        DeviceKind.Auto => "Automatic",
        DeviceKind.Keyboard => "Keyboard",
        DeviceKind.Pads => "Pads",
        DeviceKind.Synth => "Synth / module",
        DeviceKind.Drums => "Drums",
        DeviceKind.Controller => "Controller",
        DeviceKind.Wireless => "Wireless",
        DeviceKind.Interface => "MIDI interface",
        DeviceKind.Computer => "Computer / software",
        _ => "Other",
    };

    /// <summary>A filled rounded square in <paramref name="color"/> with the icon on top in white.</summary>
    public static void DrawBadge(Graphics g, DeviceKind kind, RectangleF box, Color color, bool dim = false)
    {
        var old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = RoundedRect(box, box.Width * 0.26f))
        using (var b = new SolidBrush(dim ? Theme.Mix(color, Theme.Surface, 0.6f) : color))
            g.FillPath(b, path);
        float inset = box.Width * 0.2f;
        Draw(g, kind, RectangleF.Inflate(box, -inset, -inset), dim ? Color.FromArgb(170, 255, 255, 255) : Theme.OnColor(color));
        g.SmoothingMode = old;
    }

    /// <summary>Draws the icon's lines inside <paramref name="r"/>.</summary>
    public static void Draw(Graphics g, DeviceKind kind, RectangleF r, Color color)
    {
        float w = r.Width, h = r.Height, x = r.X, y = r.Y;
        float lw = Math.Max(1.2f, w / 11f);
        using var pen = new Pen(color, lw) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var fill = new SolidBrush(color);
        PointF P(float fx, float fy) => new(x + fx * w, y + fy * h);
        RectangleF R(float fx, float fy, float fw, float fh) => new(x + fx * w, y + fy * h, fw * w, fh * h);

        switch (kind)
        {
            case DeviceKind.Keyboard:
            {
                var body = R(0, 0.18f, 1, 0.64f);
                using (var p = RoundedRect(body, w * 0.08f)) g.DrawPath(pen, p);
                for (int i = 1; i < 6; i++)
                {
                    float kx = body.X + body.Width * i / 6f;
                    g.DrawLine(pen, kx, body.Y + lw, kx, body.Bottom - lw);
                }
                foreach (int i in new[] { 1, 2, 4, 5 })
                {
                    float kx = body.X + body.Width * i / 6f;
                    g.FillRectangle(fill, kx - w * 0.05f, body.Y, w * 0.1f, body.Height * 0.55f);
                }
                break;
            }
            case DeviceKind.Pads:
                for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    var cell = R(i * 0.36f, j * 0.36f, 0.28f, 0.28f);
                    using var p = RoundedRect(cell, w * 0.05f);
                    if ((i + j) % 3 == 0) g.FillPath(fill, p);
                    else g.DrawPath(pen, p);
                }
                break;
            case DeviceKind.Synth:
            {
                // a sine wave over three knobs
                var pts = new PointF[24];
                for (int i = 0; i < pts.Length; i++)
                {
                    float t = i / (float)(pts.Length - 1);
                    pts[i] = P(t, 0.3f - 0.22f * MathF.Sin(t * MathF.PI * 2));
                }
                g.DrawLines(pen, pts);
                for (int i = 0; i < 3; i++)
                {
                    var knob = R(0.04f + i * 0.34f, 0.66f, 0.26f, 0.26f);
                    g.DrawEllipse(pen, knob);
                    var c = new PointF(knob.X + knob.Width / 2, knob.Y + knob.Height / 2);
                    g.DrawLine(pen, c, new PointF(c.X + knob.Width * 0.25f * (i - 1), knob.Y + lw));
                }
                break;
            }
            case DeviceKind.Drums:
            {
                g.DrawEllipse(pen, R(0.08f, 0.32f, 0.84f, 0.26f));
                g.DrawLine(pen, P(0.08f, 0.45f), P(0.08f, 0.8f));
                g.DrawLine(pen, P(0.92f, 0.45f), P(0.92f, 0.8f));
                g.DrawArc(pen, R(0.08f, 0.66f, 0.84f, 0.26f), 0, 180);
                g.DrawLine(pen, P(0.25f, 0.05f), P(0.48f, 0.4f));
                g.DrawLine(pen, P(0.78f, 0.05f), P(0.55f, 0.4f));
                break;
            }
            case DeviceKind.Controller:
                for (int i = 0; i < 3; i++)
                {
                    float fx = 0.17f + i * 0.33f;
                    g.DrawLine(pen, P(fx, 0.05f), P(fx, 0.95f));
                    float pos = i switch { 0 => 0.65f, 1 => 0.3f, _ => 0.55f };
                    using var p = RoundedRect(R(fx - 0.12f, pos - 0.08f, 0.24f, 0.16f), w * 0.03f);
                    g.FillPath(fill, p);
                }
                break;
            case DeviceKind.Wireless:
            {
                var c = P(0.5f, 0.82f);
                g.FillEllipse(fill, c.X - w * 0.08f, c.Y - w * 0.08f, w * 0.16f, w * 0.16f);
                for (int i = 1; i <= 3; i++)
                {
                    float rad = w * 0.24f * i;
                    g.DrawArc(pen, c.X - rad, c.Y - rad, rad * 2, rad * 2, 225, 90);
                }
                break;
            }
            case DeviceKind.Interface:
            {
                // a 5-pin DIN socket
                var ring = R(0.06f, 0.06f, 0.88f, 0.88f);
                g.DrawEllipse(pen, ring);
                var c = P(0.5f, 0.5f);
                float pr = w * 0.07f;
                foreach (float a in new[] { 180f, 225f, 270f, 315f, 360f })
                {
                    float rad = a * MathF.PI / 180f;
                    var pc = new PointF(c.X + MathF.Cos(rad) * w * 0.26f, c.Y + MathF.Sin(rad) * w * 0.26f);
                    g.FillEllipse(fill, pc.X - pr, pc.Y - pr, pr * 2, pr * 2);
                }
                g.FillRectangle(fill, c.X - w * 0.07f, ring.Bottom - lw - h * 0.12f, w * 0.14f, h * 0.12f);
                break;
            }
            case DeviceKind.Computer:
            {
                using (var p = RoundedRect(R(0.02f, 0.08f, 0.96f, 0.62f), w * 0.06f)) g.DrawPath(pen, p);
                g.DrawLine(pen, P(0.5f, 0.7f), P(0.5f, 0.88f));
                g.DrawLine(pen, P(0.25f, 0.92f), P(0.75f, 0.92f));
                break;
            }
            default:
            {
                // a musical note
                g.FillEllipse(fill, R(0.12f, 0.62f, 0.34f, 0.28f));
                g.DrawLine(pen, P(0.44f, 0.74f), P(0.44f, 0.08f));
                g.DrawBezier(pen, P(0.44f, 0.08f), P(0.6f, 0.2f), P(0.86f, 0.22f), P(0.82f, 0.48f));
                break;
            }
        }
    }

    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Max(0.1f, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
