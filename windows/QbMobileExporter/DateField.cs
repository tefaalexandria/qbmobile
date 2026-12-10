using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace QbMobileExporter;

/// <summary>One clean date field. The stock DateTimePicker drew badly inside the mirrored Arabic window: its
/// dropdown glyph came out as a clipped dash and the field looked like two boxes stitched together, so the field is
/// drawn here instead: a white plate with one hairline, the date in a box he can also type into, and a small arrow
/// that opens a calendar. A typed date has to be a real day in dd/MM/yyyy; anything else is refused, never quietly
/// corrected. Nothing about the date is computed here: it is the day he typed or picked.</summary>
public class DateField : Panel
{
    static readonly string[] Shapes = { "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "dd.MM.yyyy", "d.M.yyyy" };

    readonly TextBox box = new()
    {
        BorderStyle = BorderStyle.None, TextAlign = HorizontalAlignment.Center,
        RightToLeft = RightToLeft.No, BackColor = Color.FromArgb(0xFB, 0xFD, 0xFE),
        Font = new Font("Segoe UI", 9.5f), ForeColor = Theme.Ink, Dock = DockStyle.Fill,
        MaxLength = 10
    };
    // A painted triangle, not a font glyph: a glyph depends on the font having it, a drawn triangle cannot fail.
    readonly Panel arrow = new() { Dock = DockStyle.Fill, BackColor = Color.FromArgb(0xFB, 0xFD, 0xFE), Cursor = Cursors.Hand };
    DateTime _value = DateTime.Today;
    bool _valid = true;
    bool _hover;

    public DateTime Value
    {
        get => _value;
        set
        {
            _value = value == default ? DateTime.Today : value.Date;
            if (box != null) box.Text = Text(_value);
            SetValid(true);
        }
    }

    /// <summary>True when the box holds a real day. A half-typed or impossible date is not valid, and nothing else
    /// is put in its place.</summary>
    public bool IsValid => Parse(box.Text, out _);

    /// <summary>Takes what is in the box. A real date becomes the value; anything else leaves the value alone and
    /// turns the field red, so the export can refuse instead of using a date he did not mean.</summary>
    public bool Commit()
    {
        if (Parse(box.Text, out var d))
        {
            _value = d;
            box.Text = Text(d);
            SetValid(true);
            return true;
        }
        SetValid(false);
        return false;
    }

    public DateField()
    {
        BackColor = Color.FromArgb(0xFB, 0xFD, 0xFE);
        Height = 34;
        // The arrow sits in the second column, which is the left edge in a mirrored window: the date stays nearest
        // the right edge where the caption is.
        // Two parts, placed by hand in OnLayout: the button is 26px wide whatever the field does, so it can never be
        // squeezed into a sliver the way a table cell did, and the glyph always has room.
        Controls.Add(arrow);
        Controls.Add(box);
        arrow.Paint += (_, e) => DrawCalendar(e.Graphics, GlyphRect(), _hover ? Theme.Rail : Theme.Muted);
        arrow.MouseEnter += (_, _) => { _hover = true; arrow.Invalidate(); };
        arrow.MouseLeave += (_, _) => { _hover = false; arrow.Invalidate(); };
        // A real date from the first moment the control exists: nothing may ever read an empty value or paint before
        // there is one. Today is the default; the caller may replace it before the field is shown.
        Value = DateTime.Today;

        box.Leave += (_, _) => Commit();
        box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { Commit(); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Escape) { box.Text = Text(_value); SetValid(true); e.SuppressKeyPress = true; }
        };
        arrow.Click += (_, _) => Open();
        Paint += (_, e) =>
        {
            var colour = _valid ? Theme.Line : Color.FromArgb(0xC0, 0x39, 0x2B);
            ControlPaint.DrawBorder(e.Graphics, ClientRectangle, colour, ButtonBorderStyle.Solid);
            // the hairline between the date and the button, so the two halves read as one field
            var x = arrow.Right;
            if (x > 0 && x < Width) e.Graphics.DrawLine(new Pen(colour), x, 1, x, Height - 2);
        };
    }

    /// <summary>The button sits at the left edge of the field (the far side from the date), the box takes the rest.
    /// Placed by hand so no table cell can shrink it.</summary>
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var pad = Math.Max(2, (int)Math.Round(3 * DeviceDpi / 96.0));
        var w = Math.Max(20, (int)Math.Round(26 * DeviceDpi / 96.0));
        var h = Math.Max(10, Height - pad * 2);
        arrow.SetBounds(pad, pad, w, h);
        // The box spans the whole field so the date sits in the middle of it, not in the middle of what is left
        // beside the button; the button sits on top of its left end.
        box.SetBounds(pad, pad, Math.Max(10, Width - pad * 2), h);
    }

    /// <summary>Where the little calendar is drawn: centred in the button, and never smaller than 12px.</summary>
    Rectangle GlyphRect()
    {
        var side = Math.Min(15, Math.Max(11, Math.Min(arrow.Width - 6, arrow.Height - 6)));
        return new Rectangle(arrow.Width / 2 - side / 2, arrow.Height / 2 - side / 2, side, side);
    }

    /// <summary>A calendar, drawn: body, two legs, a header line and six day cells. Never a font glyph and never an
    /// icon file, because neither can be relied on; if the drawing itself fails, three dots stand in for it so the
    /// button is never an empty square.</summary>
    static void DrawCalendar(Graphics g, Rectangle r, Color colour)
    {
        try
        {
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(colour, 1.1f);
            using var fill = new SolidBrush(colour);
            g.DrawRectangle(pen, r.X, r.Y + 2, r.Width, r.Height - 3);
            g.DrawLine(pen, r.X, r.Y + 6, r.Right, r.Y + 6);
            g.DrawLine(pen, r.X + 4, r.Y, r.X + 4, r.Y + 4);
            g.DrawLine(pen, r.Right - 4, r.Y, r.Right - 4, r.Y + 4);
            for (var row = 0; row < 2; row++)
                for (var col = 0; col < 3; col++)
                    g.FillRectangle(fill, r.X + 3 + col * 4, r.Y + 8 + row * 3, 2, 2);
            g.SmoothingMode = old;
        }
        catch
        {
            using var fill = new SolidBrush(colour);
            for (var i = 0; i < 3; i++) g.FillEllipse(fill, r.X + 2 + i * 4, r.Y + r.Height / 2 - 1, 2, 2);
        }
    }

    void SetValid(bool ok)
    {
        if (_valid == ok) return;
        _valid = ok;
        Invalidate();
    }

    static string Text(DateTime d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>dd/MM/yyyy, and the same with single digits, a dash or a dot. Arabic-Indic digits are read as the
    /// digits they are, because his keyboard may well type them. The day itself still has to exist.</summary>
    static bool Parse(string raw, out DateTime day)
    {
        day = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var s = new string(raw.Trim().Select(Normal).ToArray());
        return DateTime.TryParseExact(s, Shapes, CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
    }

    static char Normal(char c) => c switch
    {
        >= '\u0660' and <= '\u0669' => (char)('0' + (c - '\u0660')),  // ٠-٩
        >= '\u06F0' and <= '\u06F9' => (char)('0' + (c - '\u06F0')),  // ۰-۹
        _ => c
    };

    /// <summary>The calendar. The host gets an explicit size: a control host with AutoSize off and no size lays out at
    /// zero and throws inside the dropdown, which is the crash he saw when he clicked the field.</summary>
    void Open()
    {
        try
        {
            var cal = new MonthCalendar { MaxSelectionCount = 1, ShowToday = true };
            cal.SetDate(_value);
            var host = new ToolStripControlHost(cal) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false, Size = cal.PreferredSize };
            var dd = new ToolStripDropDown { Padding = Padding.Empty, AutoClose = true, RightToLeft = RightToLeft.Yes };
            dd.Items.Add(host);
            cal.DateSelected += (_, e) => { Value = e.Start; dd.Close(); };
            dd.Show(this, 0, Height);
            cal.Focus();
        }
        catch (Exception e)
        {
            // A calendar that will not open must never take the program with it: the field still takes a typed date.
            try { box.Focus(); box.SelectionStart = box.TextLength; } catch { }
            System.Diagnostics.Debug.WriteLine("calendar: " + e);
        }
    }
}
