using System.Reflection;
using System.Windows.Forms;

namespace QbMobileExporter;

/// <summary>The same details the Android app carries, in his order, with no website because he chose none.</summary>
public class AboutForm : Form
{
    Label _head = new();
    int _bodyNeed;

    /// <summary>The numbers as the window actually came out, written to the log when he opens the box: the frame,
    /// the client area, where the last row ends and whether it is inside it. A dialog that fits cannot lie here.</summary>
    public string Measured =>
        "الإطار " + Width + "×" + Height + " · مساحة المحتوى " + ClientSize.Width + "×" + ClientSize.Height +
        " · آخر صف عند " + (_head.Height + _bodyNeed) + " · " +
        (_head.Height + _bodyNeed <= ClientSize.Height ? "كله ظاهر" : "ناقص");

    public AboutForm()
    {
        Text = "عن البرنامج"; RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
        Width = 520; Height = 430; StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        Font = new Font("Segoe UI", 10);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        var v = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
        var head = _head = new Label { Dock = DockStyle.Top, Height = 86, TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 20, FontStyle.Bold), ForeColor = Color.SeaGreen, Text = "QB MOBILE\nالإصدار " + v };

        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 0, Padding = new Padding(18, 6, 18, 6) };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        // RowCount starts at zero and each row is added with its own style at its own index. It used to start at 7,
        // so the six 40px styles landed on the seven empty rows above the content while the real rows were left to
        // size themselves: that is the empty block he saw, and it pushed the fields off the bottom edge.
        void Add(string k, string val, bool link = false)
        {
            var row = t.RowCount; t.RowCount = row + 1;
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            t.Controls.Add(new Label { Text = k, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, ForeColor = Color.Gray }, 0, row);
            var l = new Label { Text = val, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, AutoEllipsis = true,
                Font = new Font("Segoe UI", 11, FontStyle.Bold), ForeColor = link ? Color.SeaGreen : Color.Black };
            if (link) { l.Cursor = Cursors.Hand; l.Click += (_, _) => Open(val); }
            t.Controls.Add(l, 1, row);
        }
        Add("المكتب", "مكتب أحمد توفيق للمحاسبة");
        Add("المحاسب", "أحمد توفيق — محاسب قانوني");
        Add("المكان", "الإسكندرية");
        Add("موبايل", "01270180195", true);
        Add("الإيميل", "ebnalex@gmail.com", true);
        Add("GitHub", "github.com/tefaalexandria", true);

        var close = new Button { Text = "إغلاق", Dock = DockStyle.Bottom, Height = 44, DialogResult = DialogResult.OK };
        Controls.Add(t); Controls.Add(head); Controls.Add(close);
        AcceptButton = close; CancelButton = close;

        // The window is sized to what it holds, so no field can end up below its edge. Every row is a fixed 40px and
        // the header and the button are fixed too, so the height the body needs is the sum of the rows it has, not a
        // number typed in by hand: 6 rows x 40 + the table's own padding = the body, plus 86 for the header and 44
        // for the button. If that ever grows past 75% of the screen the body scrolls instead of running off it.
        var body = t.Padding.Vertical;
        foreach (RowStyle rs in t.RowStyles) body += (int)rs.Height;
        var maxBody = (int)(Screen.FromControl(this).WorkingArea.Height * 0.75) - head.Height - close.Height;
        if (body > maxBody) { body = maxBody; t.AutoScroll = true; }
        _bodyNeed = body;
        ClientSize = new Size(ClientSize.Width, head.Height + body + close.Height);
    }

    static void Open(string val)
    {
        var target = val.Contains('@') ? "mailto:" + val : val.StartsWith("0") ? "tel:" + val : "https://" + val;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) { MessageBox.Show("مش قادر أفتحه: " + e.Message); }
    }
}
