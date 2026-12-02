using BorderlessFlatWindow.Application.Navigation;

namespace BorderlessFlatWindow.Application.Preferences;

// Legacy storage compatibility only. Manual navigation and its registrations have been removed.
public enum ManualNavigationShortcut { Default, ControlAltN, ControlAltM }
public enum AppearanceTheme { System = 0, Light = 2, Dark = 3 }
public enum TransitionEffectKind { Scan = 0, Iris = 1, Decode = 2, Doors = 3, Reduced = 4 }

public sealed record UserPreferences(NavigationInputOptions Navigation, ManualNavigationShortcut Shortcut = ManualNavigationShortcut.Default,
    bool AutomaticAdmission = true, bool FollowWallpaper = true, bool AnimateOverview = true, bool ShortcutMenu = true)
{
    public NavigationKeyBindings Bindings { get; init; } = NavigationKeyBindings.Default;
    public AppearanceTheme Theme { get; init; } = AppearanceTheme.System;
    public TransitionEffectKind Transition { get; init; } = TransitionEffectKind.Scan;
    public bool ShowPrologue { get; init; } = true;
    public bool WallpaperPortals { get; init; } = true;
    public bool SoundEnabled { get; init; } = true;
    public double SoundVolume { get; init; } = 0.7;
    public static UserPreferences Default { get; } = new(new NavigationInputOptions());
    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Navigation);
        if (!Enum.IsDefined(Shortcut)) throw new ArgumentException("不支持的导航组合。");
        if (!Enum.IsDefined(Theme)) throw new ArgumentException("不支持的外观主题。");
        if (!Enum.IsDefined(Transition)) throw new ArgumentException("不支持的转场动画效果。");
        if (double.IsNaN(SoundVolume) || double.IsInfinity(SoundVolume) || SoundVolume is < 0 or > 1)
            throw new ArgumentException("无效的音效音量。");
        ArgumentNullException.ThrowIfNull(Bindings); Bindings.Validate();
    }
}

public interface IPreferencesStore : IDisposable
{
    bool CanWrite { get; }
    UserPreferences? Load();
    void Save(UserPreferences preferences);
}
