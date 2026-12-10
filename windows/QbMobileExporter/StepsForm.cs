using System.Windows.Forms;

namespace QbMobileExporter;

/// <summary>His own seven-step export guide, in his words and his order, on the same screen the rest of the program
/// uses. Nothing here is generated: each step is a title he wrote and the body under it. The window is sized from
/// what the steps measure, so no step and no button is ever cut off.</summary>
public class StepsForm : Form
{
    static readonly (string title, string body)[] Steps =
    {
        ("افتح QuickBooks Desktop", "افتح الشركة المطلوب تصدير بياناتها باستخدام حساب Administrator."),
        ("تأكد من وضع التشغيل", "تأكد أن الشركة مفتوحة في وضع Multi-User Mode."),
        ("افتح برنامج QB MOBILE", "شغّل برنامج التصدير على جهاز الكمبيوتر."),
        ("اختر الشركة", "اختر اسم الشركة التي تريد تصدير بياناتها من القائمة."),
        ("اضغط تصدير", "اضغط على زر Export لبدء تصدير البيانات."),
        ("وافق على رسالة QuickBooks", "ستظهر رسالة تأكيد من QuickBooks للسماح لبرنامج QB MOBILE بالوصول إلى بيانات الشركة. اختر Yes أو Allow Access، وفعّل خيار السماح الدائم إذا كان متاحًا وكنت تثق في البرنامج."),
        ("اكتمل التصدير", "انتظر حتى ينتهي التصدير، وسيتم إنشاء ملف بامتداد .TEFA جاهز للنقل إلى تطبيق Android.")
    };

    readonly Panel head = new() { Dock = DockStyle.Top, Height = 66, BackColor = Theme.Rail, Padding = new Padding(22, 12, 22, 8) };
    readonly FlowLayoutPanel list = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(16, 14, 16, 10), BackColor = Theme.Ground };
    readonly Panel footer = new() { Dock = DockStyle.Bottom, Height = 52, BackColor = Theme.Band, Padding = new Padding(24, 9, 24, 9) };
    const int textWidth = 500;

    public StepsForm()
    {
        Text = "QB MOBILE " + AppVersion.Text; RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
        StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false; Font = new Font("Segoe UI", 10); BackColor = Theme.Ground;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        var headTitle = Theme.Text("خطوات التصدير", 13, Color.White, true); headTitle.Dock = DockStyle.Top; headTitle.Height = 26;
        var headSub = Theme.Text("سبع خطوات، بالترتيب، من فتح الشركة إلى ملف .TEFA", 8.5f, Color.FromArgb(0xE4, 0xEF, 0xF2));
        headSub.Dock = DockStyle.Top; headSub.Height = 18;
        head.Controls.Add(headSub); head.Controls.Add(headTitle);

        for (var i = 0; i < Steps.Length; i++)
        {
            var card = Theme.Card();
            card.AutoSize = true; card.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            card.MinimumSize = new Size(textWidth + 74, 0);
            card.Margin = new Padding(0, 0, 0, 10);
            var row = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 2, RowCount = 1, BackColor = Color.Transparent, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 44));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var num = new Label
            {
                Text = (i + 1).ToString(), AutoSize = false, Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.TopCenter, Font = new Font("Segoe UI", 15, FontStyle.Bold), ForeColor = Theme.Rail
            };
            var text = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Color.Transparent };
            text.Controls.Add(new Label
            {
                Text = Steps[i].title, AutoSize = true, MaximumSize = new Size(textWidth, 0), Margin = new Padding(0, 0, 0, 2),
                Font = new Font("Segoe UI", 11, FontStyle.Bold), ForeColor = Theme.Ink
            });
            text.Controls.Add(new Label
            {
                Text = Steps[i].body, AutoSize = true, MaximumSize = new Size(textWidth, 0), Margin = new Padding(0, 0, 0, 0),
                Font = new Font("Segoe UI", 9.5f), ForeColor = Theme.Muted
            });
            row.Controls.Add(num, 0, 0); row.Controls.Add(text, 1, 0);
            card.Controls.Add(row);
            list.Controls.Add(card);
        }

        var close = Theme.Flat("إغلاق", Color.FromArgb(0xF2, 0xF8, 0xFA), Theme.Ink, Theme.Line, 34, new Font("Segoe UI", 10, FontStyle.Bold));
        close.Dock = DockStyle.Left; close.Width = 110; close.DialogResult = DialogResult.OK;
        footer.Controls.Add(close);

        Controls.Add(list); Controls.Add(footer); Controls.Add(head);
        AcceptButton = close; CancelButton = close;
        ClientSize = new Size(textWidth + 74 + list.Padding.Horizontal + 24, 640);
    }

    /// <summary>Measured after the window is laid out, so the sum uses the real text metrics at the real DPI: the list
    /// is as tall as its seven cards plus the gaps between them. Only if that is taller than the screen is the height
    /// capped, and then only the list scrolls while إغلاق keeps its own space at the bottom.</summary>
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var need = list.Padding.Vertical;
        foreach (Control c in list.Controls) need += c.PreferredSize.Height + c.Margin.Vertical;
        var maxH = Screen.FromControl(this).WorkingArea.Height - 80;
        var room = maxH - head.Height - footer.Height;
        var body = Math.Min(need, Math.Max(120, room));
        list.AutoScroll = need > body;
        ClientSize = new Size(ClientSize.Width, head.Height + body + footer.Height);
    }
}
