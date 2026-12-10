using System.Reflection;
using System.Windows.Forms;

namespace QbMobileExporter;

/// <summary>The same details the Android app carries, in his order, with no website because he chose none.</summary>
public class AboutForm : Form
{
    public AboutForm()
    {
        Text = "عن البرنامج"; RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
        Width = 520; Height = 430; StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        Font = new Font("Segoe UI", 10);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        var v = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
        var head = new Label { Dock = DockStyle.Top, Height = 86, TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 20, FontStyle.Bold), ForeColor = Color.SeaGreen, Text = "QB MOBILE\nالإصدار " + v };

        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 7, Padding = new Padding(18, 6, 18, 6) };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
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
    }

    static void Open(string val)
    {
        var target = val.Contains('@') ? "mailto:" + val : val.StartsWith("0") ? "tel:" + val : "https://" + val;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) { MessageBox.Show("مش قادر أفتحه: " + e.Message); }
    }
}
