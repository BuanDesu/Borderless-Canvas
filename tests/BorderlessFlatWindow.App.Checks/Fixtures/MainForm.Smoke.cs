using System.Drawing.Imaging;
using BorderlessFlatWindow.Application.Bookmarks;
using BorderlessFlatWindow.Presentation.Views;

namespace BorderlessFlatWindow.App;

internal sealed partial class MainForm
{
    internal Bitmap RenderSmokeBitmap()
    {
        if (!showWithoutActivation) throw new InvalidOperationException("Synthetic rendering only.");
        terminalHost.EnsureLayout();
        using var ms = new MemoryStream(terminalHost.RenderSyntheticPng());
        using var decoded = new Bitmap(ms);
        var copy = new Bitmap(decoded.Width, decoded.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(copy);
        g.DrawImageUnscaled(decoded, 0, 0);
        return copy;
    }

    internal void PrepareSampleSmoke() => terminalHost.SwitchSection(TerminalSection.Home);

    internal void PrepareRuntimeChromeSmoke()
    {
        if (!showWithoutActivation) throw new InvalidOperationException("Verification entry only.");
        terminalHost.SwitchSection(TerminalSection.Diagnostics, DiagnosticsSubView.Windows);
    }

    internal void PrepareRuntimePageSmoke(int index, int diagnostic = 0)
    {
        var section = index switch
        {
            0 => TerminalSection.Home,
            1 => TerminalSection.Diagnostics,
            2 => TerminalSection.Recovery,
            _ => TerminalSection.Settings
        };
        var sub = (DiagnosticsSubView)Math.Clamp(diagnostic, 0, 3);
        terminalHost.SwitchSection(section, sub);
    }

    internal void CheckTraySmoke()
    {
        InitializeTray();
        if (tray!.Icon?.Handle == 0 || tray.Icon is null || !tray.Visible) throw new InvalidOperationException("Tray icon resource is missing.");
        using (var icon = tray.Icon.ToBitmap())
        {
            if (icon.Width < 16 || icon.Height < 16) throw new InvalidOperationException("Tray icon is too small.");
            var visible = 0;
            for (var y = 0; y < icon.Height; y++) for (var x = 0; x < icon.Width; x++) if (icon.GetPixel(x, y).A > 128) visible++;
            if (visible < icon.Width * icon.Height / 2) throw new InvalidOperationException("Tray icon artwork is transparent.");
        }
        Hide();
        if (Visible) throw new InvalidOperationException("Manager did not hide.");
        trayOpen!.PerformClick(); System.Windows.Forms.Application.DoEvents();
        if (!Visible || WindowState != FormWindowState.Normal) throw new InvalidOperationException("Tray open action did not restore the manager.");
        if (trayPause!.Enabled || trayOverview!.Enabled || !traySettings!.Enabled || tray!.Text.Length > 63)
            throw new InvalidOperationException("Idle tray command state is invalid.");
        trayRecovery!.PerformClick(); System.Windows.Forms.Application.DoEvents();
        if (terminalHost.CurrentSection != TerminalSection.Recovery) throw new InvalidOperationException("Tray recovery action did not select the recovery page.");
        CheckTrayCommands();
        tray!.Visible = false; tray.Dispose(); tray = null; trayMenu!.Dispose(); trayMenu = null;
        lastTrayPresentation = null;
    }

    internal void PrepareCatalogSmoke()
    {
        terminalHost.SwitchSection(TerminalSection.Diagnostics, DiagnosticsSubView.Windows);
        showExcludedWindows = true;
        RefreshCatalog();
        SyncTerminalState();
    }

    internal void PrepareDisplaySmoke()
    {
        terminalHost.SwitchSection(TerminalSection.Diagnostics, DiagnosticsSubView.Displays);
        displays.RefreshDisplays();
        SyncTerminalState();
    }

    internal void PrepareLiveSmoke()
    {
        terminalHost.SwitchSection(TerminalSection.Diagnostics, DiagnosticsSubView.LiveMap);
        RefreshCatalog();
        terminalHost.LiveRadar.FitToContent();
    }

    internal (int WindowCount, bool Watching) GetTrackingDiagnostics() =>
        (liveWorkspace.Windows.Count, listener?.IsRunning == true);

    internal void PrepareRecoverySmoke()
    {
        terminalHost.SwitchSection(TerminalSection.Recovery);
        recovery.RefreshJournal();
        SyncTerminalState();
    }

    internal void CheckRecoveryErrorSmoke()
    {
        terminalHost.SwitchSection(TerminalSection.Recovery);
        recovery.CheckCorruptJournalSmoke();
        SyncTerminalState();
    }

    internal void PrepareBookmarkSmoke()
    {
        bookmarks.Add("工作区", new(0, 0));
        bookmarks.Add("工作区", new(-4800, 2700));
        bookmarks.Add("资料", new(9600, -3600));
        terminalHost.SwitchSection(TerminalSection.Diagnostics, DiagnosticsSubView.Bookmarks);
        SyncTerminalState();
    }

    internal void PrepareBookmarkSearchSmoke()
    {
        terminalHost.View.BookmarkSearchInput = "资料";
        System.Windows.Forms.Application.DoEvents();
    }

    internal void CheckBookmarkCommandsSmoke()
    {
        terminalHost.View.ClearBookmarkSearch();
        var added = bookmarks.Add("组件测试标签", management.BookmarkPosition)
            ?? throw new InvalidOperationException("Bookmark creation command failed.");
        bookmarks.Rename(added.Id, "组件重命名");
        if (bookmarks.Collection.Items.Single(item => item.Id == added.Id).Name != "组件重命名")
            throw new InvalidOperationException("Label rename command failed.");
        bookmarks.Remove(added.Id);
        if (bookmarks.Collection.Items.Any(item => item.Id == added.Id))
            throw new InvalidOperationException("Label deletion command failed.");
        SyncTerminalState();
        var first = bookmarks.Collection.Items.FirstOrDefault();
        if (first is not null)
        {
            terminalHost.View.BookmarkNameInput = "先前输入";
            terminalHost.View.BookmarkSearchInput = first.Name;
            SyncTerminalState(first.Id);
            if (terminalHost.View.BookmarkNameInput != first.Name)
                throw new InvalidOperationException("Label query selection left a stale name field.");
        }
    }

    internal void ReloadBookmarksSmoke() { bookmarks.Reload(); SyncTerminalState(); }

    internal void ResetBookmarksSmoke()
    {
        if (!bookmarks.BackupAndReset()) throw new InvalidOperationException(bookmarks.Message);
        SyncTerminalState();
    }
}
