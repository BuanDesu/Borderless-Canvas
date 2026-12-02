using System.Text.Json;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Windows.WindowGroups;

namespace BorderlessFlatWindow.Windows.Checks;

internal static class WindowGroupStorageChecks
{
    internal static int Run()
    {
        try
        {
            var path = StorageChecks.NewPath("window-groups");
            var editor = JsonWindowGroupStore.ApplicationToken(@"C:\Synthetic\Editor.exe");
            var browser = JsonWindowGroupStore.ApplicationToken(@"c:\synthetic\BROWSER.exe");
            Require(browser == JsonWindowGroupStore.ApplicationToken(@"C:\SYNTHETIC\browser.exe"), "Matching changed with path casing.");
            var group = new WindowGroup(Guid.NewGuid(), "编辑和浏览", WindowLayoutTemplate.MainAndStack, [editor, null, browser]);
            using (var library = new WindowGroupLibrary(() => new JsonWindowGroupStore(path)))
            {
                library.Reload();
                Require(library.CanWrite && !File.Exists(path) && library.Add(group), "Group was not saved atomically.");
                using var second = new WindowGroupLibrary(() => new JsonWindowGroupStore(path));
                second.Reload();
                Require(!second.CanWrite && second.Error is not null && !second.Add(group), "Concurrent writer acquired the same library.");
                Require(!library.Add(new WindowGroup(Guid.NewGuid(), group.Name, group.Template, group.Slots)) && library.CanWrite,
                    "Duplicate group label was accepted or disabled valid writes.");
            }
            var intact = File.ReadAllText(path);
            Require(!intact.Contains("Synthetic", StringComparison.OrdinalIgnoreCase) && !intact.Contains(".exe", StringComparison.OrdinalIgnoreCase),
                "Raw application paths entered the group file.");
            using (var json = JsonDocument.Parse(intact))
                Require(json.RootElement.GetProperty("Groups")[0].EnumerateObject().Select(field => field.Name).Order()
                    .SequenceEqual(new[] { "Id", "Name", "Slots", "Template" }), "Unexpected fields were saved.");
            using var reopened = new WindowGroupLibrary(() => new JsonWindowGroupStore(path));
            reopened.Reload();
            var restored = reopened.Groups.Single();
            Require(restored.Id == group.Id && restored.Name == group.Name && restored.Template == group.Template && restored.Slots.SequenceEqual(group.Slots),
                "Saved name, template or empty/matched slots changed after restart.");
            File.WriteAllText(path, intact.Replace("\"Version\": 1", "\"Version\": 1, \"Version\": 1", StringComparison.Ordinal));
            var corrupt = File.ReadAllBytes(path);
            var alternative = new WindowGroup(Guid.NewGuid(), "New group", group.Template, group.Slots);
            Require(!reopened.Add(alternative) && reopened.Groups.Count == 1, "External modifications were overwritten.");
            reopened.Reload();
            Require(!reopened.CanWrite && !reopened.Add(alternative) && File.ReadAllBytes(path).SequenceEqual(corrupt),
                "Corrupt group data was overwritten after a reload.");
            Console.WriteLine("PASS Window groups retain only label/template/app fingerprints, reopen, and preserve concurrent or corrupt changes");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine("FAIL Window group store: " + error.Message); return 1; }
    }

    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
