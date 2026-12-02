using System.Runtime.InteropServices;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.App;

internal sealed class InputStatusForm : Form
{
    private readonly bool passive;
    private readonly TextBox content = new()
    {
        Name = "InputStatusReport",
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        Dock = DockStyle.Fill,
        BorderStyle = BorderStyle.FixedSingle,
        AccessibleName = "输入状态详情"
    };

    internal InputStatusForm(bool passive)
    {
        this.passive = passive;
        var p = RhineTheme.Current;
        Text = "RHINE TELEMETRY // 输入状态";
        Name = "InputStatus";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new(440, 480);
        MinimumSize = new(380, 400);
        ShowInTaskbar = false;
        MinimizeBox = MaximizeBox = false;
        Padding = new(16);
        BackColor = p.CanvasBackdropSolid;
        ForeColor = p.InkPrimary;
        Font = RhineGdiPrimitives.CreatePrimaryFont(10);

        content.Font = RhineGdiPrimitives.CreateMonoFont(9.5f);
        content.BackColor = p.SurfaceElevated;
        content.ForeColor = p.InkPrimary;

        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 54, FlowDirection = FlowDirection.RightToLeft, BackColor = p.CanvasBackdropSolid };
        var close = new Button
        {
            Text = "关闭",
            Size = new(100, 40),
            FlatStyle = FlatStyle.Flat,
            BackColor = p.SurfaceSubtle,
            ForeColor = p.InkPrimary
        };
        close.FlatAppearance.BorderColor = p.StructureBorderStrong;

        var copy = new Button
        {
            Text = "复制报告",
            Name = "CopyInputStatus",
            Size = new(120, 40),
            FlatStyle = FlatStyle.Flat,
            BackColor = p.SignalAmber,
            ForeColor = p.OnSignalAmber
        };
        copy.FlatAppearance.BorderColor = p.SignalAmberBright;

        close.Click += (_, _) => Close();
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(content.Text); copy.Text = "已复制"; }
            catch (ExternalException) { copy.Text = "复制重试"; }
        };
        actions.Controls.AddRange([close, copy]);
        Controls.Add(content);
        Controls.Add(actions);
        if (passive) Opacity = 0;
    }

    internal void SetReport(string report) { content.Text = report; content.SelectAll(); }
    protected override bool ShowWithoutActivation => passive;
    protected override CreateParams CreateParams
    {
        get { var value = base.CreateParams; if (passive) value.ExStyle |= 0x08000000; return value; }
    }
    protected override bool ProcessCmdKey(ref Message message, Keys keys)
    {
        if (keys == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref message, keys);
    }
}
