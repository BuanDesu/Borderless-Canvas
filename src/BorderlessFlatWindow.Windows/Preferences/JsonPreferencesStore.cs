using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using BorderlessFlatWindow.Application.Navigation;
using BorderlessFlatWindow.Application.Preferences;

namespace BorderlessFlatWindow.Windows.Preferences;

/// <summary>Bounded, strict configuration with an optional exclusive writer and atomic replacement.</summary>
public sealed class JsonPreferencesStore : IPreferencesStore
{
    public const int MaxBytes = 64 * 1024;
    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BorderlessFlatWindow", "settings.json");
    private readonly FileStream? lease;
    private byte[]? signature;
    private bool loadedValid, disposed;
    public string FilePath { get; }
    public bool CanWrite => !disposed && lease is not null && loadedValid;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 16 };
    public JsonPreferencesStore(string path)
    {
        FilePath = Path.GetFullPath(path); Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        try { lease = new(FilePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
    public static void EnsureSeparateDataFiles(string settings, string recovery, string bookmarks, params string[] additional)
    {
        var paths = new[] { settings, recovery, bookmarks }.Concat(additional).Select(Path.GetFullPath).ToArray();
        if (paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != paths.Length)
            throw new ArgumentException("设置、恢复日志、工作区与窗口组文件必须使用不同路径。");
    }
    private byte[]? Read()
    {
        FileStream stream;
        try { stream = new(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (FileNotFoundException) { return null; }
        using (stream)
        {
            if (stream.Length > MaxBytes) throw new InvalidDataException("设置超过 64 KiB 读取限制。");
            using var buffer = new MemoryStream(); var block = new byte[4096]; int count;
            while ((count = stream.Read(block)) > 0)
            { if (buffer.Length + count > MaxBytes) throw new InvalidDataException("设置超过读取限制。"); buffer.Write(block, 0, count); }
            return buffer.ToArray();
        }
    }
    public UserPreferences? Load()
    {
        ObjectDisposedException.ThrowIf(disposed, this); loadedValid = false;
        var bytes = Read(); signature = bytes is null ? null : SHA256.HashData(bytes);
        if (bytes is null) { loadedValid = true; return null; }
        try
        {
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("设置必须是一个对象。");
            var names = document.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
            if (names.Distinct(StringComparer.Ordinal).Count() != names.Length) throw new InvalidDataException("设置包含重复字段。");
            var dto = JsonSerializer.Deserialize<Dto>(bytes, Options) ?? throw new InvalidDataException("设置为空。");
            if (dto.Version is not (1 or 2 or 3 or 4 or 5 or 6 or 7) || dto.Version >= 2 && (dto.PointerSpeed is null || dto.ShortcutMenu is null)
                || dto.Version >= 3 && dto.KeyBindings is null
                || dto.Version >= 4 && (dto.Theme is null || !document.RootElement.GetProperty("KeyBindings").TryGetProperty("Layout", out _))
                || dto.Version >= 5 && NewBindingNames.Any(name => !document.RootElement.GetProperty("KeyBindings").TryGetProperty(name, out _))
                || dto.Version >= 6 && !document.RootElement.GetProperty("KeyBindings").TryGetProperty(nameof(NavigationKeyBindings.OperationWheelModifiers), out _)
                || dto.Version >= 7 && (dto.Transition is null || dto.ShowPrologue is null || dto.WallpaperPortals is null || dto.SoundEnabled is null || dto.SoundVolume is null)
                || dto.VerticalWheel is null || dto.HorizontalWheel is null || dto.TwoButtonDrag is null || dto.WheelDistance is null
                || dto.Shortcut is null || dto.AutomaticAdmission is null || dto.FollowWallpaper is null || dto.AnimateOverview is null)
                throw new InvalidDataException("设置版本或字段不完整。");
            var bindings = dto.KeyBindings ?? NavigationKeyBindings.Default;
            if (dto.Version < 4)
            {
                var existing = new[] { bindings.Overview, bindings.Crosshair, bindings.Touch, bindings.Pin, bindings.Home, bindings.Back };
                var layout = new[] { NavigationKeyBindings.Default.Layout }.Concat(Enumerable.Range(0x41, 26).Select(key => new KeyChord(3, (uint)key)));
                bindings = bindings with { Layout = layout.First(chord => !existing.Contains(chord)) };
            }
            if (dto.Version < 6)
                bindings = bindings with
                {
                    PageLeft = MigrateDefaultPageChord(bindings, bindings.PageLeft, NavigationKeyBindings.Default.PageLeft),
                    PageRight = MigrateDefaultPageChord(bindings, bindings.PageRight, NavigationKeyBindings.Default.PageRight),
                    PageUp = MigrateDefaultPageChord(bindings, bindings.PageUp, NavigationKeyBindings.Default.PageUp),
                    PageDown = MigrateDefaultPageChord(bindings, bindings.PageDown, NavigationKeyBindings.Default.PageDown),
                };
            var value = new UserPreferences(new NavigationInputOptions(dto.VerticalWheel.Value, dto.HorizontalWheel.Value, dto.TwoButtonDrag.Value, dto.WheelDistance.Value, dto.PointerSpeed ?? 1),
                (ManualNavigationShortcut)dto.Shortcut.Value, dto.AutomaticAdmission.Value, dto.FollowWallpaper.Value, dto.AnimateOverview.Value, dto.ShortcutMenu ?? true)
                {
                    Bindings = bindings,
                    Theme = dto.Theme == 1 ? AppearanceTheme.System : (AppearanceTheme)(dto.Theme ?? 0),
                    Transition = (TransitionEffectKind)(dto.Transition ?? (int)TransitionEffectKind.Scan),
                    ShowPrologue = dto.ShowPrologue ?? true,
                    WallpaperPortals = dto.WallpaperPortals ?? true,
                    SoundEnabled = dto.SoundEnabled ?? true,
                    SoundVolume = dto.SoundVolume ?? 0.7
                };
            value.Validate(); loadedValid = true; return value;
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException)
        { throw new InvalidDataException("设置文件无效；原文件已保留。", error); }
    }
    private void EnsureUnchanged()
    {
        if (!CanWrite) throw new IOException("设置只读或尚未成功读取。");
        var current = Read(); var hash = current is null ? null : SHA256.HashData(current);
        if (signature is null ? hash is not null : hash is null || !signature.SequenceEqual(hash))
            throw new IOException("设置已被外部修改，请重新读取或明确保存当前选择。");
    }
    public void Save(UserPreferences preferences)
    {
        ObjectDisposedException.ThrowIf(disposed, this); preferences.Validate(); EnsureUnchanged();
        var navigation = preferences.Navigation;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Dto(7, navigation.VerticalWheel, navigation.HorizontalWheel, navigation.TwoButtonDrag,
            navigation.WheelDistance, (int)preferences.Shortcut, preferences.AutomaticAdmission, preferences.FollowWallpaper, preferences.AnimateOverview,
            // Older v4 readers require this field when rolling back.
            false, navigation.PointerSpeed, preferences.ShortcutMenu, preferences.Bindings, (int)preferences.Theme,
            (int)preferences.Transition, preferences.ShowPrologue, preferences.WallpaperPortals, preferences.SoundEnabled, preferences.SoundVolume), Options);
        var temporary = FilePath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            { output.Write(bytes); output.Flush(flushToDisk: true); }
            EnsureUnchanged(); File.Move(temporary, FilePath, overwrite: true); signature = SHA256.HashData(bytes);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    public void Dispose() { if (disposed) return; disposed = true; lease?.Dispose(); }
    private static readonly string[] NewBindingNames =
        [nameof(NavigationKeyBindings.CyclePrevious), nameof(NavigationKeyBindings.CycleNext), nameof(NavigationKeyBindings.PageLeft),
            nameof(NavigationKeyBindings.PageRight), nameof(NavigationKeyBindings.PageUp), nameof(NavigationKeyBindings.PageDown)];
    private static KeyChord MigrateDefaultPageChord(NavigationKeyBindings bindings, KeyChord configured, KeyChord currentDefault)
        => configured == new KeyChord(11, currentDefault.Key)
            && !bindings.Global.Concat([bindings.Home, bindings.Back]).Contains(currentDefault)
            ? currentDefault : configured;
    private sealed record Dto(int? Version, bool? VerticalWheel, bool? HorizontalWheel, bool? TwoButtonDrag, int? WheelDistance,
        int? Shortcut, bool? AutomaticAdmission, bool? FollowWallpaper, bool? AnimateOverview, bool? EdgePan = null, double? PointerSpeed = null,
        bool? ShortcutMenu = null, NavigationKeyBindings? KeyBindings = null, int? Theme = null,
        int? Transition = null, bool? ShowPrologue = null, bool? WallpaperPortals = null, bool? SoundEnabled = null, double? SoundVolume = null);
}
