using System.Reflection;
using System.Windows.Forms;

namespace QbMobileExporter;

/// <summary>The same details the Android app carries, in his order, with no website because he chose none. The ground
/// is QuickBooks' light title band, his mark sits on it, and every row lives in one white card. The window is sized
/// from what it measures, at whatever DPI and font it is drawn with, never from a number typed in by hand.</summary>
public class AboutForm : Form
{
    readonly Panel topHost = new() { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Theme.TitleBand };
    readonly TableLayoutPanel topTable = new() { Dock = DockStyle.Top, ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Theme.TitleBand };
    readonly Panel midHost = new() { Dock = DockStyle.Fill, BackColor = Theme.TitleBand, Padding = new Padding(24, 4, 24, 14) };
    readonly TableLayoutPanel rows = new() { Dock = DockStyle.Top, ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
    readonly Panel card = Theme.Card();
    readonly Panel footer = new() { Dock = DockStyle.Bottom, Height = 52, BackColor = Theme.Band, Padding = new Padding(24, 9, 24, 9) };
    int _topNeed, _bodyNeed;

    /// <summary>The numbers as the window actually came out, written to the log when he opens the box: the frame,
    /// the client area, where the last row ends and whether it is inside it. A dialog that fits cannot lie here.</summary>
    public string Measured =>
        "الإطار " + Width + "×" + Height + " · مساحة المحتوى " + ClientSize.Width + "×" + ClientSize.Height +
        " · آخر صف عند " + (_topNeed + _bodyNeed) + " · " +
        (_topNeed + _bodyNeed <= ClientSize.Height ? "كله ظاهر" : "ناقص");

    public AboutForm()
    {
        Text = "QB MOBILE " + AppVersion.Text; RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        Font = new Font("Segoe UI", 10); BackColor = Theme.TitleBand;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        var v = AppVersion.Text;

        // His mark at its own proportion (272 wide, 161 tall) on the light ground, then the name and the version.
        // The credit that used to sit under the mark is now the first row of the card, where he asked for it.
        var logo = new PictureBox { Size = new Size(272, 161), SizeMode = PictureBoxSizeMode.Zoom, Anchor = AnchorStyles.None, TabStop = false, Margin = new Padding(0, 8, 0, 0) };
        try { var img = LogoImage(); if (img != null) logo.Image = img; } catch { }
        var head = new Label
        {
            Text = "QB MOBILE\nالإصدار " + v, AutoSize = true, TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 19, FontStyle.Bold), ForeColor = Theme.TealText, Anchor = AnchorStyles.None,
            Margin = new Padding(0, 10, 0, 6)
        };
        topTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        topTable.Controls.Add(logo, 0, 0); topTable.Controls.Add(head, 0, 1);
        topHost.Controls.Add(topTable);

        card.Dock = DockStyle.Top;
        card.AutoSize = true; card.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Add(string k, string val, bool link = false)
        {
            // A hairline between rows, as its own 1px row so no control has to be stacked to draw it.
            if (rows.RowCount > 0)
            {
                var sep = rows.RowCount; rows.RowCount = sep + 1;
                rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 1));
                var line = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Line, Margin = new Padding(0) };
                rows.Controls.Add(line, 0, sep); rows.SetColumnSpan(line, 2);
            }
            var row = rows.RowCount; rows.RowCount = row + 1;
            rows.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var key = new Label { Text = k, AutoSize = true, Anchor = AnchorStyles.Right, TextAlign = ContentAlignment.MiddleRight, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 9), Margin = new Padding(0, 9, 0, 9) };
            var l = new Label { Text = val, AutoSize = true, Anchor = AnchorStyles.Right, TextAlign = ContentAlignment.MiddleRight, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), ForeColor = link ? Theme.TealText : Theme.Ink, Margin = new Padding(0, 9, 0, 9) };
            if (link) { l.Cursor = Cursors.Hand; l.Click += (_, _) => Open(val); }
            rows.Controls.Add(key, 0, row); rows.Controls.Add(l, 1, row);
        }
        Add("تصميم", "المحاسب القانوني أحمد توفيق");
        Add("المكان", "الإسكندرية");
        Add("موبايل", "01270180195", true);
        Add("الإيميل", "ebnalex@gmail.com", true);
        Add("GitHub", "github.com/tefaalexandria", true);
        card.Controls.Add(rows);
        midHost.Controls.Add(card);

        var close = Theme.Flat("إغلاق", Color.FromArgb(0xF2, 0xF8, 0xFA), Theme.Ink, Theme.Line, 34, new Font("Segoe UI", 10, FontStyle.Bold));
        close.Dock = DockStyle.Left; close.Width = 110; close.DialogResult = DialogResult.OK;
        footer.Controls.Add(close);

        Controls.Add(midHost); Controls.Add(footer); Controls.Add(topHost);
        AcceptButton = close; CancelButton = close;
        ClientSize = new Size(520, 500);
    }

    /// <summary>The window is fitted after it is laid out, so the measurement uses the fonts and the DPI it is really
    /// drawn with. Nothing here is a fixed height: the card is as tall as its rows, and the footer is always given its
    /// own space, so إغلاق can never be pushed off the bottom. Only when the screen is genuinely too short is the
    /// height capped, and then only the card scrolls.</summary>
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Fit();
    }

    void Fit()
    {
        var top = topTable.PreferredSize.Height + topHost.Padding.Vertical;
        var cardNeed = card.PreferredSize.Height + midHost.Padding.Vertical;
        var foot = footer.Height;
        var maxH = Screen.FromControl(this).WorkingArea.Height - 80;
        _topNeed = top;
        if (top + cardNeed + foot > maxH)
        {
            var mid = Math.Max(80, maxH - top - foot);
            midHost.AutoScroll = true;
            _bodyNeed = mid;
            ClientSize = new Size(ClientSize.Width, top + mid + foot);
        }
        else
        {
            midHost.AutoScroll = false;
            _bodyNeed = cardNeed;
            ClientSize = new Size(ClientSize.Width, top + cardNeed + foot);
        }
    }

    /// <summary>The mark, embedded in the exe: no file beside the program and no link, so it cannot go missing.</summary>
    public static Image LogoImage()
    {
        var asm = Assembly.GetExecutingAssembly();
        var name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("logo.png", StringComparison.OrdinalIgnoreCase));
        if (name == null) return null;
        using var st = asm.GetManifestResourceStream(name);
        if (st == null) return null;
        using var ms = new MemoryStream();
        st.CopyTo(ms);
        ms.Position = 0;
        // GDI+ keeps the stream alive for as long as the Image is: the bitmap is copied off it so the stream can close
        using var tmp = Image.FromStream(ms);
        return new Bitmap(tmp);
    }

    static void Open(string val)
    {
        var target = val.Contains('@') ? "mailto:" + val : val.StartsWith("0") ? "tel:" + val : "https://" + val;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) { MessageBox.Show("مش قادر أفتحه: " + e.Message); }
    }
}
