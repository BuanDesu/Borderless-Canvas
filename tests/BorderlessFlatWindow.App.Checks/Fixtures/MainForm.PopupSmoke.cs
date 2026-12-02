namespace BorderlessFlatWindow.App;

internal sealed partial class MainForm
{
    internal void PreparePopupSmoke()
    {
        var scale = DeviceDpi / 96f;
        ClientSize = new((int)(432 * scale), (int)(700 * scale));
        MinimumSize = new((int)(360 * scale), (int)(540 * scale));
        FormBorderStyle = FormBorderStyle.None;
        Padding = Padding.Empty;
        UpdatePopupRegion();
        terminalHost.EnsureLayout();
        PerformLayout();
    }
}
