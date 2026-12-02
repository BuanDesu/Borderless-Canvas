namespace BorderlessFlatWindow.App;

/// <summary>Retains Button accessibility, mnemonics and dialog semantics, owns every painted pixel.</summary>
internal sealed class ChromeButton : Button
{
    internal Action<Graphics>? Artwork;
    private bool selectedChoice;
    [System.ComponentModel.DefaultValue(false)]
    internal bool SelectedChoice
    {
        get => selectedChoice;
        set { if (selectedChoice != value) { selectedChoice = value; Invalidate(); } }
    }
    internal ChromeButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; UseVisualStyleBackColor = false;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(ChromeTheme.Ink);
        if (Artwork is { } paint) paint(e.Graphics); else ChromeTheme.PaintButton(this, e.Graphics);
    }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // Initialize every buffer pixel. The native region exposes the actual parent outside the keycap.
        e.Graphics.Clear(ChromeTheme.Ink);
    }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}
