using System.Text.Json;
using System.Text.Json.Nodes;
using BorderlessFlatWindow.Application;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Application.Navigation;
using BorderlessFlatWindow.Application.Preferences;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Windows.Preferences;

namespace BorderlessFlatWindow.Windows.Checks;

internal static class PreferencesStorageChecks
{
    internal static int Run()
    {
        var cases = new (string Name, Action Run)[] {
            ("Preferences persist only approved choices and reopen without runtime or window data", RoundTrip),
            ("Malformed, incomplete, future, duplicate and invalid preference fields preserve original bytes", InvalidFiles),
            ("Concurrent preference instances load saved choices with one cooperating writer", Lease),
            ("Preference replacement failure preserves the previous document and cleans the temporary", ReplaceFailure),
            ("External preference edits cannot be silently overwritten", ExternalEdit),
            ("Oversized preferences are rejected before parsing or overwriting", Oversized),
            ("Invalid preference writes never replace the saved document", InvalidWrite),
            ("Preference paths cannot alias recovery or bookmarks through case or relative segments", SeparatePaths),
            ("Version-one preferences migrate in memory and preserve new pointer and shortcut choices after saving", Migration),
            ("Composition storage preserves page coordinates, shape, names and app matches without window identity", CompositionStorage) };
        var failures = 0;
        foreach (var (name, run) in cases)
        { try { run(); Console.WriteLine("PASS " + name); } catch (Exception error) { failures++; Console.WriteLine("FAIL " + name + ": " + error.Message); } }
        Console.WriteLine($"{cases.Length - failures}/{cases.Length} preference storage checks passed."); return failures == 0 ? 0 : 1;
    }
    private static string NewPath() => StorageChecks.NewPath("preferences");
    private static UserPreferences Custom => new(new(false, false, true, 330, pointerSpeed: 1.75), ManualNavigationShortcut.ControlAltN, false, false, false, false)
        { Bindings = NavigationKeyBindings.Default with { Touch = new(7, 0x54), Home = new(3, 0x48), Back = new(3, 0x42), Layout = new(7, 0x4C),
                CyclePrevious = new(7, 0x59), PageLeft = new(15, 0x25), OperationWheelModifiers = 6 },
            Theme = AppearanceTheme.System, Transition = TransitionEffectKind.Iris, ShowPrologue = false, WallpaperPortals = false, SoundEnabled = false, SoundVolume = 0.35 };
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    private static void Throws<T>(Action action) where T : Exception
    { try { action(); } catch (T) { return; } throw new InvalidOperationException("Expected " + typeof(T).Name); }
    private static void RoundTrip()
    {
        var path = NewPath(); using (var store = new JsonPreferencesStore(path))
        {
            Require(store.Load() is null && !File.Exists(path) && store.CanWrite, "Missing preferences were created during load.");
            store.Save(Custom);
        }
        using var reopened = new JsonPreferencesStore(path); Require(reopened.Load() == Custom && reopened.CanWrite, "Preferences did not survive reopening.");
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        var keys = json.RootElement.EnumerateObject().Select(p => p.Name).Order().ToArray();
        Require(keys.SequenceEqual(new[] { "Version", "VerticalWheel", "HorizontalWheel", "TwoButtonDrag", "WheelDistance", "Shortcut", "AutomaticAdmission", "FollowWallpaper", "AnimateOverview", "EdgePan", "PointerSpeed", "ShortcutMenu", "KeyBindings", "Theme", "Transition", "ShowPrologue", "WallpaperPortals", "SoundEnabled", "SoundVolume" }.Order()), "Unexpected runtime/identity fields were persisted.");
        Require(!json.RootElement.GetProperty("EdgePan").GetBoolean(), "The legacy field must keep edge movement off after rollback.");
    }
    private static void InvalidFiles()
    {
        var path = NewPath(); string valid;
        using (var seed = new JsonPreferencesStore(path)) { seed.Load(); seed.Save(Custom); valid = File.ReadAllText(path); }
        var samples = new List<string> { "{", "[]", "null", "{\"Version\":1," + valid.TrimStart()[1..] };
        foreach (var mutation in new Action<JsonNode>[] { n => n["Version"] = 99, n => n.AsObject().Remove("VerticalWheel"), n => n["AnimateOverview"] = null,
            n => n["Shortcut"] = 7, n => n["WheelDistance"] = 20, n => n["WheelDistance"] = 601,
            n => n["Unknown"] = true, n => n["AutomaticAdmission"] = "true", n => n["KeyBindings"] = null,
            n => n["KeyBindings"]!["Touch"]!["Modifiers"] = 8, n => n["KeyBindings"]!["Home"] = null,
            n => n["KeyBindings"]!["Touch"]!["Key"] = 0x2E, n => n["KeyBindings"]!.AsObject().Remove("Touch"),
            n => n["KeyBindings"]!["Home"]!.AsObject().Remove("Modifiers"), n => n["Theme"] = 99,
            n => n.AsObject().Remove("Theme"), n => n["KeyBindings"]!.AsObject().Remove("Layout"),
            n => n["KeyBindings"]!.AsObject().Remove("CycleNext"), n => n["KeyBindings"]!.AsObject().Remove("OperationWheelModifiers"),
            n => n["KeyBindings"]!["OperationWheelModifiers"] = 1, n => n["Transition"] = 99,
            n => n.AsObject().Remove("ShowPrologue"), n => n.AsObject().Remove("WallpaperPortals"),
            n => n.AsObject().Remove("SoundEnabled"), n => n["SoundVolume"] = 1.5 })
        { var node = JsonNode.Parse(valid)!; mutation(node); samples.Add(node.ToJsonString()); }
        foreach (var sample in samples)
        {
            File.WriteAllText(path, sample); using var store = new JsonPreferencesStore(path);
            Throws<InvalidDataException>(() => store.Load()); Require(!store.CanWrite, "Invalid load retained write capability.");
            Throws<IOException>(() => store.Save(Custom)); Require(File.ReadAllText(path) == sample, "Invalid preferences were overwritten.");
        }
    }
    private static void Lease()
    {
        var path = NewPath(); using var first = new JsonPreferencesStore(path); first.Load(); first.Save(Custom);
        using (var reader = new JsonPreferencesStore(path))
        { Require(reader.Load() == Custom && !reader.CanWrite, "Second instance could not read or acquired a writer."); Throws<IOException>(() => reader.Save(UserPreferences.Default)); }
        first.Dispose(); using var next = new JsonPreferencesStore(path); next.Load(); next.Save(UserPreferences.Default);
        Require(next.Load() == UserPreferences.Default, "Writer lease was not released.");
    }
    private static void ReplaceFailure()
    {
        var path = NewPath(); using var store = new JsonPreferencesStore(path); store.Load(); store.Save(Custom); var before = File.ReadAllBytes(path);
        using (var blocker = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var rejected = false; try { store.Save(UserPreferences.Default); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { rejected = true; }
            Require(rejected && File.ReadAllBytes(path).SequenceEqual(before), "Blocked replacement changed the document.");
        }
        Require(!Directory.EnumerateFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + ".*.tmp").Any(), "A failed temporary remains.");
    }
    private static void ExternalEdit()
    {
        var path = NewPath(); using var store = new JsonPreferencesStore(path); store.Load(); store.Save(Custom);
        var changed = JsonNode.Parse(File.ReadAllText(path))!; changed["WheelDistance"] = 600; File.WriteAllText(path, changed.ToJsonString()); var bytes = File.ReadAllBytes(path);
        Throws<IOException>(() => store.Save(UserPreferences.Default)); Require(File.ReadAllBytes(path).SequenceEqual(bytes), "External edit was overwritten.");
        store.Load(); store.Save(UserPreferences.Default); Require(store.Load() == UserPreferences.Default, "Explicit reload could not save.");
    }
    private static void Oversized()
    {
        var path = NewPath(); var bytes = new byte[JsonPreferencesStore.MaxBytes + 1]; File.WriteAllBytes(path, bytes);
        using var store = new JsonPreferencesStore(path); Throws<InvalidDataException>(() => store.Load());
        Throws<IOException>(() => store.Save(Custom)); Require(new FileInfo(path).Length == bytes.Length, "Oversized settings were replaced.");
    }
    private static void InvalidWrite()
    {
        var path = NewPath(); using var store = new JsonPreferencesStore(path); store.Load(); store.Save(Custom); var bytes = File.ReadAllBytes(path);
        Throws<ArgumentException>(() => store.Save(Custom with { Shortcut = (ManualNavigationShortcut)99 }));
        Require(File.ReadAllBytes(path).SequenceEqual(bytes), "Invalid value replaced settings.");
    }
    private static void SeparatePaths()
    {
        var path = NewPath(); var sibling = Path.Combine(Path.GetDirectoryName(path)!, ".", Path.GetFileName(path));
        Throws<ArgumentException>(() => JsonPreferencesStore.EnsureSeparateDataFiles(path, sibling, path + ".bookmarks"));
        Throws<ArgumentException>(() => JsonPreferencesStore.EnsureSeparateDataFiles(path, path + ".recovery", path.ToUpperInvariant()));
        Throws<ArgumentException>(() => JsonPreferencesStore.EnsureSeparateDataFiles(path, path + ".recovery", path + ".bookmarks", sibling));
        Require(!File.Exists(path), "Path validation created data.");
    }
    private static void Migration()
    {
        var path = NewPath();
        const string legacy = "{\"Version\":1,\"VerticalWheel\":false,\"HorizontalWheel\":true,\"TwoButtonDrag\":true,\"WheelDistance\":330,\"Shortcut\":1,\"AutomaticAdmission\":true,\"FollowWallpaper\":false,\"AnimateOverview\":true}";
        File.WriteAllText(path, legacy);
        using var store = new JsonPreferencesStore(path); var value = store.Load()!;
        Require(!value.Navigation.VerticalWheel && value.Navigation.WheelDistance == 330 && value.Navigation.PointerSpeed == 1
            && value.ShortcutMenu && File.ReadAllText(path) == legacy, "Legacy choices were lost or reading rewrote the file.");
        var previous = JsonNode.Parse(legacy)!; previous["Version"] = 2; previous["EdgePan"] = false; previous["PointerSpeed"] = 1.5; previous["ShortcutMenu"] = false;
        var versionTwo = previous.ToJsonString(); File.WriteAllText(path, versionTwo); value = store.Load()!;
        Require(value.Bindings == NavigationKeyBindings.Default && value.Navigation.PointerSpeed == 1.5 && !value.ShortcutMenu
            && File.ReadAllText(path) == versionTwo, "Version-two migration lost old choices, enabled manual keys or rewrote the file.");
        store.Save(Custom);
        var migratedDocument = JsonNode.Parse(File.ReadAllText(path))!;
        Require(migratedDocument["Version"]!.GetValue<int>() == 7, "v7 UI/audio preferences did not persist in v7.");
        migratedDocument["Version"] = 6;
        foreach (var v7Key in new[] { "Transition", "ShowPrologue", "WallpaperPortals", "SoundEnabled", "SoundVolume" })
            migratedDocument.AsObject().Remove(v7Key);
        var versionSix = migratedDocument.ToJsonString();
        File.WriteAllText(path, versionSix);
        var fromSix = store.Load()!;
        Require(fromSix.Bindings == Custom.Bindings && fromSix.Transition == TransitionEffectKind.Scan
            && fromSix.ShowPrologue && fromSix.WallpaperPortals && fromSix.SoundEnabled
            && File.ReadAllText(path) == versionSix, "Version-six migration failed or rewrote file.");
        var keys = migratedDocument["KeyBindings"]!;
        migratedDocument["Version"] = 5;
        keys.AsObject().Remove("OperationWheelModifiers");
        keys["PageRight"] = JsonSerializer.SerializeToNode(new KeyChord(11, 0x27));
        keys["PageUp"] = JsonSerializer.SerializeToNode(new KeyChord(11, 0x26));
        var versionFive = migratedDocument.ToJsonString();
        File.WriteAllText(path, versionFive);
        var oldPaging = store.Load()!.Bindings;
        Require(oldPaging == Custom.Bindings with { OperationWheelModifiers = NavigationKeyBindings.Default.OperationWheelModifiers }
            && File.ReadAllText(path) == versionFive, "Version-five migration rewrote gestures or custom page chords.");
        keys["PageLeft"] = JsonSerializer.SerializeToNode(new KeyChord(7, 0x27));
        File.WriteAllText(path, migratedDocument.ToJsonString());
        var overlapping = store.Load()!.Bindings;
        Require(overlapping.PageLeft == new KeyChord(7, 0x27) && overlapping.PageRight == new KeyChord(11, 0x27),
            "The new default must give way to an existing custom page chord.");
        foreach (var key in new[] { "CyclePrevious", "CycleNext", "PageLeft", "PageRight", "PageUp", "PageDown" }) keys.AsObject().Remove(key);
        migratedDocument["Version"] = 4; migratedDocument["Theme"] = 1;
        var versionFour = migratedDocument.ToJsonString();
        File.WriteAllText(path, versionFour);
        var older = store.Load()!;
        Require(older.Bindings == Custom.Bindings with
            { CyclePrevious = NavigationKeyBindings.Default.CyclePrevious, PageLeft = NavigationKeyBindings.Default.PageLeft,
                OperationWheelModifiers = NavigationKeyBindings.Default.OperationWheelModifiers }
            && older.Theme == Custom.Theme && File.ReadAllText(path) == versionFour, "Version-four bindings or theme changed during migration.");
        migratedDocument["Version"] = 3; migratedDocument.AsObject().Remove("Theme");
        keys.AsObject().Remove("Layout"); keys["Touch"] = JsonSerializer.SerializeToNode(NavigationKeyBindings.Default.Layout);
        var previousText = migratedDocument.ToJsonString(); File.WriteAllText(path, previousText);
        var migrated = store.Load()!;
        Require(migrated.Theme == AppearanceTheme.System && migrated.Bindings.Touch == NavigationKeyBindings.Default.Layout
            && migrated.Bindings.Layout != migrated.Bindings.Touch && migrated.Bindings.Home == Custom.Bindings.Home
            && migrated.Navigation == Custom.Navigation && migrated.AutomaticAdmission == Custom.AutomaticAdmission
            && File.ReadAllText(path) == previousText, "Version-three migration changed existing bindings or settings.");
        store.Save(Custom); Require(store.Load() == Custom, "The migrated settings could not be saved as v7.");
    }

    private static void CompositionStorage()
    {
        var path = NewPath();
        var window = Guid.NewGuid();
        var page = new CanvasPage(-8, 13);
        var area = new RectD(new(-6400, 11700), new(800, 900));
        var tree = FibonacciTiling.Empty.Add(window, null, area).Split(window, TileAxis.Rows, FibonacciTiling.GoldenRatio);
        var appMatch = new string('A', 64);
        var matched = new Dictionary<Guid, string> { [tree.Assignments.First().Slot] = appMatch };
        using (var store = new JsonTilingStore(path))
        {
            Require(store.Load().Count == 0, "Composition fixture was not empty.");
            store.Save(new Dictionary<string, TilingRegion> { [page.Key] = new("示例", tree, ApplicationMatches: matched) },
                true, new Dictionary<string, CanvasPage> { ["screen-synthetic"] = page });
        }
        using var reloaded = new JsonTilingStore(path);
        var value = reloaded.Load()[page.Key];
        Require(reloaded.Paging && reloaded.Pages["screen-synthetic"] == page && value.Name == "示例"
            && value.Layout.ExportShape().SequenceEqual(tree.ExportShape()) && !value.Layout.WindowIds.Any()
            && value.ApplicationMatches!.Single().Value == appMatch && !File.ReadAllText(path).Contains(window.ToString(), StringComparison.OrdinalIgnoreCase),
            "Page layout lost saved choices or leaked its live assignments.");
    }
}
