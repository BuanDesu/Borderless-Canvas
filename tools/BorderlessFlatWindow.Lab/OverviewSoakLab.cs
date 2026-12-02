using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Forms;
using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Overview;
using BorderlessFlatWindow.Application.Preferences;
using BorderlessFlatWindow.Core.Appearance;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation;
using BorderlessFlatWindow.Windows;

namespace BorderlessFlatWindow.App;

/// <summary>Exercises the full native presenter over time with only nonactivating, synthetic source windows.</summary>
internal static class OverviewSoakLab
{
    private static readonly TimeSpan IdleSample = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan BetweenCycles = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan TransitionTimeout = TimeSpan.FromSeconds(8);

    internal static int Run(string output, TimeSpan duration)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        using var report = new StreamWriter(new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
        using var process = Process.GetCurrentProcess();
        using var coordinator = new LabWindow { Opacity = 0, Bounds = new(-12000, -12000, 100, 40) };
        var work = Screen.PrimaryScreen!.WorkingArea;
        var area = new PixelRect(work.Left, work.Top, work.Right, work.Bottom);
        var cases = (from count in new[] { 10, 30, 60 }
                     from simple in new[] { true, false }
                     from previews in new[] { true, false }
                     select new LoadCase(count, simple, previews)).ToArray();
        var completed = new int[cases.Length];
        var elapsed = Stopwatch.StartNew();
        Exception? failure = null;
        var cycle = 0;
        Write(new { Event = "Started", SchemaVersion = 1, Minutes = duration.TotalMinutes, OsBuild = Environment.OSVersion.Version.Build,
            area.Width, area.Height, RenderingTier = CompositionSurface.RenderingTier, DesktopCaptured = false, InputInjected = false });
        coordinator.Shown += async (_, _) =>
        {
            try
            {
                while (elapsed.Elapsed < duration)
                {
                    var index = cycle % cases.Length;
                    var load = cases[index];
                    RecordCycle(++cycle, load, await Exercise(process, area, load));
                    completed[index]++;
                    await Task.Delay(BetweenCycles);
                }
                if (completed.Contains(0)) throw new InvalidOperationException("The run ended before exercising every load, theme and preview combination.");
                Write(new { Event = "Completed", Cycles = cycle, ElapsedSeconds = elapsed.Elapsed.TotalSeconds,
                    Coverage = cases.Select((load, index) => new { load.Count, load.Simple, load.Previews, Cycles = completed[index] }).ToArray() });
            }
            catch (Exception error)
            {
                failure = error;
                Write(new { Event = "Failed", Cycle = cycle, ElapsedSeconds = elapsed.Elapsed.TotalSeconds, Error = error.GetType().Name });
            }
            finally { coordinator.Close(); }
        };
        System.Windows.Forms.Application.Run(coordinator);
        if (failure is not null)
        {
            Console.Error.WriteLine(failure.Message);
            return 1;
        }
        Console.WriteLine($"Overview soak completed {cycle} cycles across all load cases.");
        return 0;

        void Write<T>(T row) => report.WriteLine(JsonSerializer.Serialize(row));

        void RecordCycle(int index, LoadCase load, Sample sample)
        {
            process.Refresh();
            Write(new { Event = "Cycle", Cycle = index, ElapsedSeconds = elapsed.Elapsed.TotalSeconds, load.Count, load.Simple, load.Previews,
                Resources = sample, ProcessHandles = process.HandleCount, PrivateBytes = process.PrivateMemorySize64,
                WorkingSetBytes = process.WorkingSet64, CpuMs = process.TotalProcessorTime.TotalMilliseconds,
                GdiObjects = GetGuiResources(process.Handle, 0), UserObjects = GetGuiResources(process.Handle, 1) });
        }
    }

    private static async Task<Sample> Exercise(Process process, PixelRect area, LoadCase load)
    {
        BorderlessFlatWindow.Presentation.DesignSystem.RhineTheme.SetOverrideForChecks(load.Simple
            ? BorderlessFlatWindow.Presentation.DesignSystem.RhinePalette.ClinicalLight
            : BorderlessFlatWindow.Presentation.DesignSystem.RhinePalette.TerminalDark);
        var camera = new Camera2D(PointD.Zero, area.Size);
        var sources = new List<LabWindow>(load.Count);
        try
        {
            var models = new CanvasWindow[load.Count];
            var previews = new OverviewPreviewSource[load.Count];
            for (var i = 0; i < load.Count; i++)
            {
                var x = 40 + i % 6 * 125;
                var y = 50 + i / 6 * 90;
                var source = new LabWindow { Bounds = new(area.Left + x, area.Top + y, 210, 140),
                    BackColor = Color.FromArgb(100 + i * 7 % 100, 100 + i * 11 % 100, 150 + i * 3 % 100) };
                sources.Add(source);
                source.Show();
                source.Update();
                var id = Guid.NewGuid();
                models[i] = new(id, $"Synthetic {i + 1}", new(new(x, y), new(210, 140)));
                previews[i] = new(id, new NativeWindowIdentity(source.Handle, (uint)process.Id, process.StartTime.ToFileTimeUtc()), false);
            }
            await Task.Delay(80);
            var watch = Stopwatch.StartNew();
            OverviewLoadBenchmark.MeasuredPort? port = null;
            using var overview = new NativeOverviewPresenter(models, camera, area, null, [camera.Bounds], showWithoutActivation: true,
                fixturePreviewPort: hwnd => port = new(new DwmOverviewPreviewPort(hwnd)));
            overview.SetFixturePreviews(load.Previews);
            overview.SetPreviewSources(previews);
            overview.PrepareHiddenHost();
            if (overview.Visible || overview.LivePreviewCount != 0) throw new InvalidOperationException("Hidden preparation presented previews.");
            overview.PreparePresentation();
            var handle = overview.Handle;
            var opened = false;
            overview.Shown += (_, _) => opened = true;
            overview.Show(false);
            await WaitFor(() => opened && overview.Visible && !overview.IsTransitioning, "The overview did not reach its open endpoint.");
            var openMs = watch.Elapsed.TotalMilliseconds;
            var frames = overview.FrameCount;
            var live = overview.LivePreviewCount;
            await Task.Delay(IdleSample);
            if (!overview.FramesStopped || overview.FrameCount != frames) throw new InvalidOperationException("The idle overview produced animation callbacks.");
            var foreground = WindowEventListener.ForegroundWindow;
            if (foreground == handle || sources.Any(source => source.Handle == foreground))
                throw new InvalidOperationException("An owned fixture took foreground.");
            if (port is null || (load.Previews ? live == 0 : live != 0)) throw new InvalidOperationException("Live preview resources did not match the selected mode.");
            watch.Restart();
            overview.ToggleOverview();
            await WaitFor(() => overview.IsDisposed, "The overview did not close.");
            if (overview.LivePreviewCount != 0 || port.Active != 0 || port.Created != port.Released)
                throw new InvalidOperationException("A closed overview retained thumbnail resources.");
            return new(openMs, watch.Elapsed.TotalMilliseconds, frames, live, port.Created, port.Released, port.Peak, overview.AnimationsEnabled);
        }
        finally { BorderlessFlatWindow.Presentation.DesignSystem.RhineTheme.SetOverrideForChecks(null); foreach (var source in sources) source.Dispose(); }
    }

    private static async Task WaitFor(Func<bool> condition, string message)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed >= TransitionTimeout) throw new TimeoutException(message);
            await Task.Delay(20);
        }
    }

    private sealed record LoadCase(int Count, bool Simple, bool Previews);
    private sealed record Sample(double OpenToEndpointMs, double CloseToEndpointMs, int OpeningCallbacks, int LivePreviews,
        int Registrations, int Releases, int PeakPreviews, bool Animated);

    private sealed class LabWindow : Form
    {
        internal LabWindow() { ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; FormBorderStyle = FormBorderStyle.FixedToolWindow; AutoScaleMode = AutoScaleMode.None; }
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get { var parameters = base.CreateParams; parameters.ExStyle |= 0x08000000; return parameters; } // WS_EX_NOACTIVATE
        }
    }

    [DllImport("user32.dll")] private static extern uint GetGuiResources(nint process, uint flags);
}
