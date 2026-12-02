using System;
using System.Collections.Generic;
using BorderlessFlatWindow.Application;
using BorderlessFlatWindow.Application.Preferences;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.DesignSystem;

namespace BorderlessFlatWindow.Presentation.Views;

public enum TerminalSection
{
    Home = 0,
    Diagnostics = 1,
    Recovery = 2,
    Settings = 3
}

public enum DiagnosticsSubView
{
    Windows = 0,
    Displays = 1,
    LiveMap = 2,
    Bookmarks = 3
}

public sealed record TerminalCandidateEntry(Guid Id, string Title, bool Checked, bool Pinned, bool Active);

public sealed record TerminalWindowEntry(Guid Id, string Title, string StatusText, string BoundsText, bool Excluded, int StatusState);

public sealed record TerminalDisplayEntry(string DeviceName, bool IsPrimary, string PhysicalBounds, string WorkAreaBounds, string DpiText);

public sealed record TerminalBookmarkEntry(Guid Id, string Name, string CoordinateText, string ShortId, int? Members = null);

public sealed class TerminalState
{
    public bool IsRunning { get; init; }
    public bool CanStart { get; init; }
    public bool CanPause { get; init; }
    public bool CanOverview { get; init; }
    public bool CanUsePanelCommands { get; init; }
    public string PrimaryButtonText { get; init; } = "开始画布";
    public string PrimaryButtonAccessibleName { get; init; } = "开始画布";
    public bool IsRecoveryAttention { get; init; }
    public bool IsRecoveryRunning { get; init; }
    public bool CanRecover { get; init; }
    public bool CanRefreshRecovery { get; init; } = true;

    public string CameraStatusText { get; init; } = "IDLE // STANDBY";
    public string NoticeText { get; init; } = "";
    public string OverviewShortcutText { get; init; } = "Ctrl+Alt+O";
    public string NavigationStatusText { get; init; } = "";
    public string InputTelemetryText { get; init; } = "";

    public CanvasWorkspace? ManagedWorkspace { get; init; }
    public Guid? ManagedActiveWindowId { get; init; }
    public RectD[] ManagedViewports { get; init; } = [];
    public IReadOnlyList<TerminalCandidateEntry> Candidates { get; init; } = [];

    public CanvasWorkspace? LiveWorkspace { get; init; }
    public RectD[] LiveViewports { get; init; } = [];
    public string LiveStatusText { get; init; } = "";

    public bool ShowExcluded { get; init; }
    public string CatalogSummary { get; init; } = "";
    public IReadOnlyList<TerminalWindowEntry> Windows { get; init; } = [];

    public string DisplaySummary { get; init; } = "";
    public string DisplayFailure { get; init; } = "";
    public IReadOnlyList<TerminalDisplayEntry> Displays { get; init; } = [];

    public string RecoveryJournalPath { get; init; } = "";
    public string RecoverySummary { get; init; } = "";

    public string BookmarkPositionText { get; init; } = "(0, 0)";
    public string BookmarkStatusText { get; init; } = "";
    public bool BookmarkCanWrite { get; init; }
    public bool WorkspaceCanCapture { get; init; }
    public bool BookmarkCanJump { get; init; }
    public bool BookmarkCanBackupReset { get; init; }
    public IReadOnlyList<TerminalBookmarkEntry> Bookmarks { get; init; } = [];

    public RhineThemePreference ThemePreference { get; init; } = RhineThemePreference.System;
    public TransitionEffectKind TransitionStyle { get; init; } = TransitionEffectKind.Scan;
    public bool ShowPrologue { get; init; } = true;
    public bool WallpaperPortals { get; init; } = true;
    public bool SoundEnabled { get; init; } = true;
    public double SoundVolume { get; init; } = 0.7;
    public bool AnimateOverview { get; init; } = true;
    public bool AutomaticAdmission { get; init; } = true;
    public bool ShortcutMenu { get; init; } = true;
    public bool IsPagingMode { get; init; }
    public string PreferencesWarning { get; init; } = "";
    public bool ShowCollapseButton { get; init; } = true;
}

public sealed class TerminalActions
{
    public Action? ToggleStartPause { get; init; }
    public Action? OpenOverview { get; init; }
    public Action? OpenArrangement { get; init; }
    public Action? OpenLayoutEditor { get; init; }
    public Action? ToggleTouchNavigation { get; init; }
    public Action? OpenNavigationSettings { get; init; }
    public Action? ShowInputReport { get; init; }
    public Action<Guid, bool>? ToggleCandidate { get; init; }
    public Action<Guid?>? SelectCandidate { get; init; }
    public Action? FitManagedMap { get; init; }
    public Action? FitLiveMap { get; init; }
    public Action<bool>? SetShowExcluded { get; init; }
    public Action? RefreshCatalog { get; init; }
    public Action? RefreshDisplays { get; init; }
    public Action<string>? BookmarkQueryChanged { get; init; }
    public Action<string>? AddBookmark { get; init; }
    public Action<string, Guid?>? SaveWorkspace { get; init; }
    public Action<Guid>? EditWorkspace { get; init; }
    public Action<Guid, string>? RenameBookmark { get; init; }
    public Action<Guid>? RemoveBookmark { get; init; }
    public Action<Guid>? JumpBookmark { get; init; }
    public Action? ReloadBookmarks { get; init; }
    public Action? BackupResetBookmarks { get; init; }
    public Action? RefreshRecovery { get; init; }
    public Action? RunRecovery { get; init; }
    public Action<RhineThemePreference>? SetThemePreference { get; init; }
    public Action<TransitionEffectKind>? SetTransitionStyle { get; init; }
    public Action<bool>? SetShowPrologue { get; init; }
    public Action<bool>? SetWallpaperPortals { get; init; }
    public Action<bool>? SetSoundEnabled { get; init; }
    public Action<double>? SetSoundVolume { get; init; }
    public Action<bool>? SetPagingMode { get; init; }
    public Action? ReplayPrologue { get; init; }
    public Action<bool>? SetAnimateOverview { get; init; }
    public Action<bool>? SetAutomaticAdmission { get; init; }
    public Action<bool>? SetShortcutMenu { get; init; }
    public Action? ReloadPreferences { get; init; }
    public Action? SavePreferences { get; init; }
    public Action? CollapseToTray { get; init; }
    public Action<TerminalSection, DiagnosticsSubView>? NavigationChanged { get; init; }
}
