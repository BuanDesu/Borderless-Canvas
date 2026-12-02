using BorderlessFlatWindow.Application.Preferences;
using BorderlessFlatWindow.Windows;
using BorderlessFlatWindow.Application.Navigation;

namespace BorderlessFlatWindow.App;

internal sealed partial class ManagedCanvasControl
{
    private readonly PreferencesSession preferences;
    private ManualNavigationShortcut preferredShortcut;
    private NavigationKeyBindings preferredBindings = NavigationKeyBindings.Default;
    private readonly List<(ToolStripMenuItem Item, Func<KeyChord> Chord)> keyHints = [];
    private ToolStripMenuItem KeyMenu(string text, Func<KeyChord> chord, EventHandler action)
    { var item = new ToolStripMenuItem(text, null, action); keyHints.Add((item, chord)); return item; }
    private void RefreshKeyHints()
    {
        foreach (var (item, chord) in keyHints) item.ShortcutKeyDisplayString = GlobalNavigationInput.Describe(chord());
        if (overviewKeyButton is { } button) hints.SetToolTip(button, "空间总览 · Tab / " + GlobalNavigationInput.Describe(preferredBindings.Overview));
        hints.SetToolTip(layoutButton, "开启或关闭当前区域的自动平铺");
    }
    private Control? overviewKeyButton;
    private bool applyingPreferences;
    private bool editingSettings;
    internal void RefreshAppearance()
    {
        RefreshMenus();
        InvalidateOverviewPreparation();
        RefreshTitleStacks();
        hud?.Invalidate();
        operationWheel?.Invalidate();
    }

    private void InitializePreferences()
    {
        ApplyPreferences();
        automaticAdmission.CheckedChanged += (_, _) => SavePreferences();
        wallpaperColors.CheckedChanged += (_, _) => SavePreferences();
        overviewAnimation.CheckedChanged += (_, _) => SavePreferences();
        shortcutContext.CheckedChanged += (_, _) => { if (!applyingPreferences) { ShortcutMenuChanged?.Invoke(shortcutContext.Checked); SavePreferences(); } };
        var menu = localSettingsMenu;
        menu.DropDownItems.Add("重新读取保存的设置", null, (_, _) =>
        {
            if (!CanUsePanelCommands || HasOverviewWork || externalRecoveryRunning) return;
            EndNavigationForEditing();
            if (preferences.Reload()) ApplyPreferences();
            notice = preferences.Warning; RefreshState();
        });
        menu.DropDownItems.Add("保存当前设置", null, (_, _) =>
        { EndNavigationForEditing(); preferences.SaveCurrent(); notice = preferences.Warning; RefreshState(); });
        menu.DropDownItems.Add("存储状态…", null, (_, _) => MessageBox.Show(this, preferences.Message, "本地设置", MessageBoxButtons.OK, MessageBoxIcon.Information));
        ChromeTheme.StyleMenu(menu.DropDown); moreMenu.Items.Add(menu);
    }
    internal void ShowNavigationSettings()
    {
        if (!CanUsePanelCommands || HasOverviewWork || externalRecoveryRunning) return;
        var owner = session;
        try
        {
            EndNavigationForEditing(); InvalidateOverviewPreparation(); editingSettings = true;
            owner?.SuspendNavigation(true); RefreshState();
            var fixture = FindForm() is MainForm { IsTransparentFixture: true };
            using var dialog = new NavigationSettingsDialog(inputOptions, preferredBindings, showWithoutActivation: fixture,
                tryBindings: value => globalInput is null || globalInput.TryChangeBindings(value, out var failure) ? null : failure);
            if (fixture) dialog.Opacity = 0;
            if (dialog.ShowFor(this) == DialogResult.OK) ApplyNavigationSettings(dialog.Options, dialog.Bindings);
        }
        finally
        {
            owner?.SuspendNavigation(false); editingSettings = false;
            if (!IsDisposed && !Disposing)
            {
                if (globalInput?.Drain().Any(e => e.Input.Kind == NavigationInputKind.Fault) == true) owner?.Pause("设置期间导航异常，已暂停恢复。");
                RefreshState();
            }
        }
    }
    internal void ShowSettingsMenu(bool appearance)
    {
        if (!CanUsePanelCommands || HasOverviewWork || externalRecoveryRunning) return;
        EndNavigationForEditing();
        var item = appearance ? appearanceMenu : localSettingsMenu;
        moreMenu.Show(this, new Point(Width, Height), ToolStripDropDownDirection.AboveLeft);
        item.Select(); item.ShowDropDown();
    }
    private void ApplyPreferences()
    {
        applyingPreferences = true;
        try
        {
            var value = preferences.Current;
            inputOptions = value.Navigation; preferredShortcut = value.Shortcut; preferredBindings = value.Bindings;
            automaticAdmission.Checked = value.AutomaticAdmission;
            wallpaperColors.Checked = value.FollowWallpaper; overviewAnimation.Checked = value.AnimateOverview;
            shortcutContext.Checked = value.ShortcutMenu;
            if (gestures is not null) gestures.Options = inputOptions;
            globalInput?.Configure(inputOptions);
            if (globalInput is not null && globalInput.KeyBindings != preferredBindings && !globalInput.TryChangeBindings(preferredBindings, out var failure))
            { preferredBindings = globalInput.KeyBindings; notice = failure; }
            InvalidateOverviewPreparation();
        }
        finally { applyingPreferences = false; }
        ShortcutMenuChanged?.Invoke(shortcutContext.Checked);
        RefreshKeyHints();
    }
    private void SavePreferences()
    {
        if (applyingPreferences) return;
        preferences.Update(new(inputOptions, preferredShortcut, automaticAdmission.Checked, wallpaperColors.Checked, overviewAnimation.Checked, shortcutContext.Checked)
            { Bindings = preferredBindings });
        notice = preferences.Warning; InvalidateOverviewPreparation(); RefreshState();
    }

    private void ApplyNavigationSettings(NavigationInputOptions options, NavigationKeyBindings bindings)
    {
        gestures?.End(DateTimeOffset.UtcNow); inputOptions = options; preferredBindings = bindings;
        if (gestures is not null) gestures.Options = inputOptions;
        globalInput?.Configure(inputOptions);
        RefreshKeyHints();
        SavePreferences();
    }

}
