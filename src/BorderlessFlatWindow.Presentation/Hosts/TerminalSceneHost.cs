using System;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using BorderlessFlatWindow.Presentation.Controls;
using BorderlessFlatWindow.Presentation.DesignSystem;
using BorderlessFlatWindow.Presentation.Views;

namespace BorderlessFlatWindow.Presentation.Hosts;

/// <summary>WinForms ElementHost adapter embedding TerminalShellView into MainForm while keeping Win32 HWND/tray ownership.</summary>
public sealed class TerminalSceneHost : ElementHost
{
    private readonly TerminalShellView view;
    private bool released;

    public TerminalSceneHost(TerminalActions actions, bool synthetic = false, RhinePalette? initialPalette = null)
    {
        view = new TerminalShellView(actions, synthetic, initialPalette);
        TabStop = true;
        Child = view;
    }

    public TerminalShellView View => view;
    public TerminalSection CurrentSection => view.CurrentSection;
    public DiagnosticsSubView CurrentDiagnosticsSubView => view.CurrentDiagnosticsSubView;
    public RhineDataGrid WindowsGrid => view.WindowsGrid;
    public RhineDataGrid DisplaysGrid => view.DisplaysGrid;
    public RhineDataGrid BookmarksGrid => view.BookmarksGrid;
    public RhineRadarPreview LiveRadar => view.LiveRadar;
    public RhineRadarPreview ManagedRadar => view.ManagedRadar;

    public void UpdateState(TerminalState state) => view.UpdateState(state);
    public void SwitchSection(TerminalSection section, DiagnosticsSubView? subView = null) => view.SwitchSection(section, subView);
    public void PlayRevealAnimation(bool allowAnimation) => view.PlayRevealAnimation(allowAnimation);
    public void ConfigureBackdrop(bool native, bool highContrast) => view.ConfigureBackdrop(native, highContrast);

    public void EnsureLayout()
    {
        if (!released && ClientSize.Width > 0 && ClientSize.Height > 0)
            view.SetViewport(Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height), DeviceDpi / 96d);
    }

    public byte[] RenderSyntheticPng()
    {
        EnsureLayout();
        return view.RenderSyntheticPng();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (view is not null) EnsureLayout();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        EnsureLayout();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !released)
        {
            released = true;
            view.Dispose();
            Child = null;
        }
        base.Dispose(disposing);
    }
}
