using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QbMobileExporter;

/// <summary>A button with light edges: a 4px radius, one hairline border and a fill that moves one step on hover, with
/// no shadow. The stock Button cannot round its corners, so the button paints itself; the region is the same rounded
/// shape, so the corners show the panel behind rather than a square block.</summary>
public class QbButton : Button
{
    bool _hover;

    public QbButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
        BackColor = Color.Transparent;
    }

    /// <summary>The fill, the hover step and the border. Set them through here so every window uses the same pair.</summary>
    public Color Fill { get; set; } = Color.FromArgb(0xF2, 0xF8, 0xFA);
    public Color BorderColor { get; set; } = Theme.Line;
    Color? _hoverFill;
    public Color HoverFill { get => _hoverFill ?? Step(Fill); set => _hoverFill = value; }

    /// <summary>One step from the fill: lighter on a dark fill, a shade darker on a light one. No shadow, no glow.</summary>
    public static Color Step(Color c)
    {
        var l = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
        return l < 0.55 ? ControlPaint.Light(c, 0.12f) : ControlPaint.Dark(c, 0.05f);
    }

    int Radius => Math.Max(2, (int)Math.Round(4 * DeviceDpi / 96.0));

    static GraphicsPath Round(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        if (r.Width <= 0 || r.Height <= 0) return p;
        var d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Width > 0 && Height > 0)
        {
            using var p = Round(new Rectangle(0, 0, Width, Height), Radius);
            Region = new Region(p);
        }
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    public override Size GetPreferredSize(Size proposed)
    {
        var ts = TextRenderer.MeasureText(Text, Font);
        var w = ts.Width + (Image != null ? Image.Width + 7 : 0) + 22;
        return new Size(w, Math.Max(ts.Height + 8, Height > 0 ? Height : 0));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = Round(r, Radius);
        using var fill = new SolidBrush(_hover ? HoverFill : Fill);
        using var pen = new Pen(BorderColor);
        g.FillPath(fill, path);
        g.DrawPath(pen, path);

        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        if (RightToLeft == RightToLeft.Yes) flags |= TextFormatFlags.RightToLeft;
        var ts = TextRenderer.MeasureText(g, Text, Font, new Size(int.MaxValue, int.MaxValue), flags);
        if (Image == null)
        {
            var box = new Rectangle(4, 0, Width - 8, Height);
            TextRenderer.DrawText(g, Text, Font, box, ForeColor, flags | TextFormatFlags.HorizontalCenter);
            return;
        }
        // The chip leads the words: on the right in a mirrored window, on the left otherwise.
        var gap = 7;
        var total = Image.Width + gap + ts.Width;
        var x = (Width - total) / 2;
        Rectangle img, txt;
        if (RightToLeft == RightToLeft.Yes)
        {
            txt = new Rectangle(x, 0, ts.Width, Height);
            img = new Rectangle(x + ts.Width + gap, (Height - Image.Height) / 2, Image.Width, Image.Height);
        }
        else
        {
            img = new Rectangle(x, (Height - Image.Height) / 2, Image.Width, Image.Height);
            txt = new Rectangle(x + Image.Width + gap, 0, ts.Width, Height);
        }
        g.DrawImage(Image, img);
        TextRenderer.DrawText(g, Text, Font, txt, ForeColor, flags);
    }
}
