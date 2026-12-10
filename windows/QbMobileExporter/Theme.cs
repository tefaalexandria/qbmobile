using System.Drawing;
using System.Drawing.Drawing2D;

namespace QbMobileExporter;

/// <summary>QuickBooks' own chrome, sampled from his screenshot of Enterprise 12.0: the slate-teal rail and panel
/// headers, the toolbar band, the light blue window ground, the content ground and the status strip. One place, so
/// every window is drawn from the same values.</summary>
public static class Theme
{
    public static readonly Color Rail = Color.FromArgb(0x55, 0x89, 0x96);
    public static readonly Color RailDark = Color.FromArgb(0x4E, 0x86, 0x93);
    public static readonly Color Band = Color.FromArgb(0xAC, 0xCA, 0xD2);
    public static readonly Color TitleBand = Color.FromArgb(0xEC, 0xF5, 0xFA);
    public static readonly Color Ground = Color.FromArgb(0xE6, 0xF0, 0xF2);
    public static readonly Color Status = Color.FromArgb(0xD7, 0xE2, 0xE4);
    public static readonly Color Ink = Color.FromArgb(0x1A, 0x2A, 0x30);
    public static readonly Color Muted = Color.FromArgb(0x4A, 0x60, 0x68);
    public static readonly Color Surface = Color.White;
    public static readonly Color Line = Color.FromArgb(0xCF, 0xDF, 0xE6);
    public static readonly Color TealText = Color.FromArgb(0x2E, 0x65, 0x72);
    public static readonly Color ChipAmber = Color.FromArgb(0xC9, 0x93, 0x2F);
    public static readonly Color ChipBlue = Color.FromArgb(0x3B, 0x7E, 0xA1);
    public static readonly Color ChipGreen = Color.FromArgb(0x4C, 0x8C, 0x4A);

    /// <summary>A white card with the hairline border the mock uses. WinForms has no radius, so the card is square;
    /// the border is painted rather than drawn by a stock control.</summary>
    public static Panel Card()
    {
        var p = new Panel { BackColor = Surface, Padding = new Padding(14, 10, 14, 10) };
        p.Paint += (_, e) => ControlPaint.DrawBorder(e.Graphics, p.ClientRectangle, Line, ButtonBorderStyle.Solid);
        return p;
    }

    /// <summary>A button with light edges in one of the palette colours: the primary action is the slate-teal with its
    /// darker border, everything else is a quiet surface with the hairline.</summary>
    public static QbButton Flat(string text, Color back, Color fore, Color? border = null, int height = 34, Font font = null)
        => new QbButton
        {
            Text = text, Fill = back, BorderColor = border ?? Line, ForeColor = fore, Height = height,
            Font = font ?? new Font("Segoe UI", 9f), UseVisualStyleBackColor = false, Cursor = Cursors.Hand
        };

    /// <summary>The small colour square that sits in front of a toolbar item, one colour per action.</summary>
    public static Image Chip(Color c)
    {
        var bmp = new Bitmap(12, 12);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var br = new SolidBrush(c);
        g.FillRectangle(br, 0, 0, 12, 12);
        return bmp;
    }

    public static Label Text(string s, float size, Color colour, bool bold = false, bool right = true)
        => new Label
        {
            Text = s, AutoSize = false, Dock = DockStyle.Fill, TextAlign = right ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular), ForeColor = colour,
            BackColor = Color.Transparent
        };
}
