using System.Diagnostics;
using System.Text.Json;
using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Application.Preferences;
using BorderlessFlatWindow.Core.Appearance;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Windows;
using BorderlessFlatWindow.Windows.WindowGroups;

namespace BorderlessFlatWindow.App;

internal sealed partial class ManagedCanvasControl
{
    internal static void CheckWindowLayouts(string output)
    {
        Directory.CreateDirectory(output);
        var currentForeground = WindowEventListener.ForegroundWindow;
        var measurements = new List<object>();
        foreach (var count in new[] { 10, 30, 60 })
        {
            var monitor = new DisplayMonitor("Synthetic primary", true, new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), 96);
            var secondary = new DisplayMonitor("Synthetic secondary", false, new(1920, 0, 15000, 1080), new(1920, 0, 15000, 1040), 96);
            var layout = new DisplayLayout([monitor, secondary]);
            var port = new SchedulingWindows(monitor.WorkArea);
            var sample = port.Current.Entries[0];
            var entries = Enumerable.Range(0, count).Select(index => new InspectedWindow(Guid.NewGuid(),
                sample.Observation with
                {
                    Handle = 200 + index, ProcessId = 7000u + (uint)index,
                    Title = $"窗口 {index + 1} · Test",
                    Bounds = new(new(index < 3 ? index * 620 : 1950 + (index - 3) * 200, 100), new(600, 400))
                }, sample.Admission)).ToArray();
            port.Current = port.Current with { Entries = entries };
            using var session = new ManagedCanvasSession(() => new(new SchedulingStore(), port), port, layout);
            var now = DateTimeOffset.UtcNow;
            if (!session.Start(entries, now)) throw new InvalidOperationException(session.Message);
            session.Observe(port.Current, entries[0].Observation.Handle, now);
            var active = session.GetLayoutForeground(entries[0].Observation.Handle);
            if (active is null) throw new InvalidOperationException("Synthetic foreground target is missing.");
            foreach (var theme in new[] { "light", "dark" })
            {
                BorderlessFlatWindow.Presentation.DesignSystem.RhineTheme.SetOverrideForChecks(theme == "dark"
            ? BorderlessFlatWindow.Presentation.DesignSystem.RhinePalette.TerminalDark
            : BorderlessFlatWindow.Presentation.DesignSystem.RhinePalette.ClinicalLight);
                foreach (var scale in count == 10 ? new[] { 1f, 1.5f, 2f } : new[] { 1f })
                for (var iteration = 1; iteration <= 2; iteration++)
                {
                    var started = Stopwatch.GetTimestamp();
                    using var dialog = new WindowLayoutDialog(session, layout, active, showWithoutActivation: true) { Opacity = 0 };
                    dialog.AutoScaleMode = AutoScaleMode.None;
                    if (scale != 1) dialog.Scale(new SizeF(scale, scale));
                    dialog.Show(); dialog.Update();
                    var ready = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    int? idlePaints = scale == 1 && iteration == 2 ? dialog.CountIdlePaints() : null;
                    if (iteration == 1)
                        dialog.CheckControls(count == 10 ? Path.Combine(output, $"{theme}-{scale * 100:0}.png") : null, entries);
                    else dialog.CheckNumberKey();
                    measurements.Add(new { count, theme, scale, iteration, readinessMs = ready, idlePaints });
                }
            }
            if (count == 10)
            {
                var path = Path.Combine(output, "synthetic-groups.json");
                var editor = new string('A', 64);
                var terminal = new string('B', 64);
                var browser = new string('C', 64);
                using var library = new WindowGroupLibrary(() => new JsonWindowGroupStore(path));
                library.Reload();
                if (!library.Add(new(Guid.NewGuid(), "示例组", WindowLayoutTemplate.Quadrants, [editor, terminal, browser, null])))
                    throw new InvalidOperationException("Synthetic group could not be saved.");
                library.Reload();
                var tokens = new Dictionary<Guid, string> { [entries[0].Id!.Value] = editor, [entries[1].Id!.Value] = browser, [entries[2].Id!.Value] = browser };
                using var dialog = new WindowLayoutDialog(session, layout, active, true, library, () => tokens) { Opacity = 0 };
                dialog.Show();
                dialog.CheckGroupControls(entries);
            }
        }
        BorderlessFlatWindow.Presentation.DesignSystem.RhineTheme.SetOverrideForChecks(null);
        if (WindowEventListener.ForegroundWindow != currentForeground) throw new InvalidOperationException("Layout fixture changed foreground.");
        File.WriteAllText(Path.Combine(output, "readiness.json"), JsonSerializer.Serialize(measurements, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("PASS Layout selector swaps slots, routes number keys and renders both themes at three synthetic scales; no desktop input or movement");
    }
}

internal sealed partial class WindowLayoutDialog
{
    internal int CountIdlePaints()
    {
        System.Windows.Forms.Application.DoEvents();
        using var shellPaint = new PaintCounter(Handle);
        using var previewPaint = new PaintCounter(preview.Handle);
        var started = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(started).TotalMilliseconds < 250)
        {
            System.Windows.Forms.Application.DoEvents();
            Thread.Sleep(2);
        }
        return shellPaint.Count + previewPaint.Count;
    }

    private sealed class PaintCounter : NativeWindow, IDisposable
    {
        internal int Count { get; private set; }
        internal PaintCounter(nint handle) => AssignHandle(handle);
        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x000F) Count++;
            base.WndProc(ref message);
        }
        public void Dispose() => ReleaseHandle();
    }

    internal void CheckControls(string? screenshot, IReadOnlyList<InspectedWindow> entries)
    {
        SelectTemplate(WindowLayoutTemplate.Quadrants);
        var before = assignments.ToArray();
        if (before.Count(id => id is not null) != 3 || !apply.Enabled) throw new InvalidOperationException("Default slots did not use current-screen windows.");
        fields[0].SelectedItem = fields[0].Items.Cast<Choice>().Single(choice => choice.Id == before[1]);
        if (assignments[0] != before[1] || assignments[1] != before[0]) throw new InvalidOperationException("Changing an occupied slot did not swap assignments.");
        fields[3].SelectedItem = fields[3].Items.Cast<Choice>().Single(choice => choice.Id == entries[3].Id);
        if (Plan?.Targets.Count != 4) throw new InvalidOperationException("An off-screen managed source could not be assigned.");
        if (fields.Any(field => field.Width < 100 || field.Right > slots.ClientSize.Width) || preview.Height < 55)
            throw new InvalidOperationException("Layout controls are clipped.");
        if (screenshot is not null)
        {
            using var image = new Bitmap(Width, Height);
            DrawToBitmap(image, new(Point.Empty, Size));
            image.Save(screenshot);
        }
        CancelButton!.PerformClick();
        if (DialogResult != DialogResult.Cancel || session.HasPending) throw new InvalidOperationException("Cancelling the preview submitted movement.");
    }

    internal void CheckNumberKey()
    {
        var message = Message.Create(Handle, 0x0100, (nint)Keys.D6, 0);
        ProcessCmdKey(ref message, Keys.D6);
        if (DialogResult != DialogResult.OK || Plan is not { Targets.Count: 1 } || session.HasPending
            || Plan.Targets[0].Bounds.Position != new PointD(960, 520))
            throw new InvalidOperationException("Number key did not choose the lower-right slot.");
    }

    internal void CheckGroupControls(IReadOnlyList<InspectedWindow> entries)
    {
        groupPicker.SelectedIndex = 1;
        if (template != WindowLayoutTemplate.Quadrants || assignments[0] != entries[0].Id || assignments.Skip(1).Any(id => id is not null)
            || fields[1].Items.Count != 1 || fields[2].Items.Count != 3 || !status.Text.Contains("待手选"))
            throw new InvalidOperationException("Saved group did not clearly leave missing/ambiguous slots empty.");
        var selected = entries[2].Id;
        fields[2].SelectedItem = fields[2].Items.Cast<Choice>().Single(choice => choice.Id == selected);
        monitors.SelectedIndex = 1;
        if (assignments[2] != selected || Plan is not { Targets.Count: 2 } || Plan.Region.Position.X != 1920)
            throw new InvalidOperationException("Changing screens lost manual choices.");
        CancelButton!.PerformClick();
        if (DialogResult != DialogResult.Cancel || session.HasPending) throw new InvalidOperationException("Group selection submitted movement without confirmation.");
    }
}
