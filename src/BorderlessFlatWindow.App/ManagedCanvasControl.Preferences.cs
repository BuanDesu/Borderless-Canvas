using BorderlessFlatWindow.Application.Navigation;
using BorderlessFlatWindow.Application.Preferences;
using BorderlessFlatWindow.Presentation.Audio;
using BorderlessFlatWindow.Presentation.DesignSystem;
using BorderlessFlatWindow.Windows;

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
    }

    private bool applyingPreferences;
    private bool editingSettings;
    private bool wallpaperColorsChecked = true;
    private bool overviewAnimationChecked = true;
    private bool shortcutContextChecked = true;
    private TransitionEffectKind transitionStyle = TransitionEffectKind.Scan;
    private bool showPrologueChecked = true;
    private bool wallpaperPortalsChecked = true;
    private bool soundEnabledChecked = true;
    private double soundVolumeValue = 0.7;

    internal bool OverviewAnimationChecked => overviewAnimationChecked;
    internal bool ShortcutContextChecked => shortcutContextChecked;
    internal TransitionEffectKind TransitionStyle => transitionStyle;
    internal bool ShowPrologueChecked => showPrologueChecked;
    internal bool WallpaperPortalsChecked => wallpaperPortalsChecked;
    internal bool SoundEnabledChecked => soundEnabledChecked;
    internal double SoundVolumeValue => soundVolumeValue;
    internal RhineThemePreference CurrentThemePreference => preferences.Current.Theme switch
    {
        AppearanceTheme.Light => RhineThemePreference.Light,
        AppearanceTheme.Dark => RhineThemePreference.Dark,
        _ => RhineThemePreference.System
    };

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
        wallpaperColors.CheckedChanged += (_, _) => { if (!applyingPreferences) { wallpaperColorsChecked = wallpaperColors.Checked; SavePreferences(); } };
        overviewAnimation.CheckedChanged += (_, _) => { if (!applyingPreferences) { overviewAnimationChecked = overviewAnimation.Checked; SavePreferences(); } };
        shortcutContext.CheckedChanged += (_, _) => { if (!applyingPreferences) { shortcutContextChecked = shortcutContext.Checked; ShortcutMenuChanged?.Invoke(shortcutContextChecked); SavePreferences(); } };
        var menu = localSettingsMenu;
        menu.DropDownItems.Add("重新读取保存的设置", null, (_, _) => ReloadPreferencesCommand());
        menu.DropDownItems.Add("保存当前设置", null, (_, _) => SavePreferencesCommand());
        menu.DropDownItems.Add("存储状态…", null, (_, _) => MessageBox.Show(this, preferences.Message, "本地设置", MessageBoxButtons.OK, MessageBoxIcon.Information));
        RhineMenuRenderer.Style(menu.DropDown); moreMenu.Items.Add(menu);
    }

    internal void ReloadPreferencesCommand()
    {
        if (!CanUsePanelCommands || HasOverviewWork || externalRecoveryRunning) return;
        EndNavigationForEditing();
        if (preferences.Reload()) ApplyPreferences();
        notice = preferences.Warning;
        RefreshState();
    }

    internal void SavePreferencesCommand()
    {
        EndNavigationForEditing();
        preferences.SaveCurrent();
        notice = preferences.Warning;
        RefreshState();
    }

    internal void SetThemePreference(RhineThemePreference next)
    {
        RhineTheme.Preference = next;
        SavePreferences();
        RefreshAppearance();
    }

    internal void SetAnimateOverview(bool value)
    {
        if (overviewAnimationChecked == value) return;
        overviewAnimationChecked = value;
        if (overviewAnimation.Checked != value) overviewAnimation.Checked = value;
        SavePreferences();
    }

    internal void SetTransitionStyle(TransitionEffectKind value)
    {
        if (transitionStyle == value) return;
        transitionStyle = value;
        SavePreferences();
    }

    internal void SetShowPrologue(bool value)
    {
        if (showPrologueChecked == value) return;
        showPrologueChecked = value;
        SavePreferences();
    }

    internal void SetWallpaperPortals(bool value)
    {
        if (wallpaperPortalsChecked == value) return;
        wallpaperPortalsChecked = value;
        SavePreferences();
    }

    internal void SetSoundEnabled(bool value)
    {
        if (soundEnabledChecked == value) return;
        soundEnabledChecked = value;
        RhineAudioEngine.Enabled = value;
        SavePreferences();
    }

    internal void SetSoundVolume(double value)
    {
        var clamped = Math.Clamp(value, 0, 1);
        if (Math.Abs(soundVolumeValue - clamped) < 0.01) return;
        soundVolumeValue = clamped;
        RhineAudioEngine.Volume = clamped;
        SavePreferences();
    }

    internal void SetShortcutMenu(bool value)
    {
        if (shortcutContextChecked == value) return;
        shortcutContextChecked = value;
        if (shortcutContext.Checked != value) shortcutContext.Checked = value;
        ShortcutMenuChanged?.Invoke(value);
        SavePreferences();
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
        var anchor = FindForm() ?? (Control)this;
        moreMenu.Show(anchor, new Point(anchor.ClientSize.Width, anchor.ClientSize.Height), ToolStripDropDownDirection.AboveLeft);
        item.Select(); item.ShowDropDown();
    }

    private void ApplyPreferences()
    {
        applyingPreferences = true;
        try
        {
            var value = preferences.Current;
            inputOptions = value.Navigation; preferredShortcut = value.Shortcut; preferredBindings = value.Bindings;
            automaticAdmissionChecked = value.AutomaticAdmission;
            wallpaperColorsChecked = wallpaperColors.Checked = value.FollowWallpaper;
            overviewAnimationChecked = overviewAnimation.Checked = value.AnimateOverview;
            shortcutContextChecked = shortcutContext.Checked = value.ShortcutMenu;
            transitionStyle = value.Transition;
            showPrologueChecked = value.ShowPrologue;
            wallpaperPortalsChecked = value.WallpaperPortals;
            soundEnabledChecked = value.SoundEnabled;
            soundVolumeValue = value.SoundVolume;
            RhineAudioEngine.Enabled = soundEnabledChecked;
            RhineAudioEngine.Volume = soundVolumeValue;
            RhineTheme.Preference = value.Theme switch
            {
                AppearanceTheme.Light => RhineThemePreference.Light,
                AppearanceTheme.Dark => RhineThemePreference.Dark,
                _ => RhineThemePreference.System
            };
            if (gestures is not null) gestures.Options = inputOptions;
            globalInput?.Configure(inputOptions);
            if (globalInput is not null && globalInput.KeyBindings != preferredBindings && !globalInput.TryChangeBindings(preferredBindings, out var failure))
            { preferredBindings = globalInput.KeyBindings; notice = failure; }
            InvalidateOverviewPreparation();
        }
        finally { applyingPreferences = false; }
        ShortcutMenuChanged?.Invoke(shortcutContextChecked);
        RefreshKeyHints();
    }

    private void SavePreferences()
    {
        if (applyingPreferences) return;
        var theme = RhineTheme.Preference switch
        {
            RhineThemePreference.Light => AppearanceTheme.Light,
            RhineThemePreference.Dark => AppearanceTheme.Dark,
            _ => AppearanceTheme.System
        };
        preferences.Update(new(inputOptions, preferredShortcut, automaticAdmissionChecked, wallpaperColorsChecked, overviewAnimationChecked, shortcutContextChecked)
            {
                Bindings = preferredBindings,
                Theme = theme,
                Transition = transitionStyle,
                ShowPrologue = showPrologueChecked,
                WallpaperPortals = wallpaperPortalsChecked,
                SoundEnabled = soundEnabledChecked,
                SoundVolume = soundVolumeValue
            });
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
