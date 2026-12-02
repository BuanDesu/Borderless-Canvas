using BorderlessFlatWindow.Application;
using BorderlessFlatWindow.Application.Bookmarks;
using BorderlessFlatWindow.Application.Overview;
using BorderlessFlatWindow.Application.Preferences;
using BorderlessFlatWindow.Core.Appearance;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation;
using BorderlessFlatWindow.Presentation.Audio;
using BorderlessFlatWindow.Presentation.Controls;
using BorderlessFlatWindow.Presentation.DesignSystem;
using BorderlessFlatWindow.Presentation.Views;
using BorderlessFlatWindow.Windows;

namespace BorderlessFlatWindow.App;

internal static class RhineDesignSystemCheck
{
    internal static void Run()
    {
        foreach (var palette in new[] { RhinePalette.ClinicalLight, RhinePalette.TerminalDark })
        {
            VerifyContrast(palette.InkPrimary, palette.CanvasBackdropSolid, 7.0, $"{(palette.IsDark ? "Dark" : "Light")} InkPrimary");
            VerifyContrast(palette.InkMuted, palette.CanvasBackdropSolid, 4.5, $"{(palette.IsDark ? "Dark" : "Light")} InkMuted");
            VerifyContrast(palette.OnSignalAmber, palette.SignalAmberBright, 4.5, $"{(palette.IsDark ? "Dark" : "Light")} OnSignalAmber");
            VerifyContrast(palette.OnSignalPhosphor, palette.SignalPhosphor, 4.5, $"{(palette.IsDark ? "Dark" : "Light")} OnSignalPhosphor");
            VerifyContrast(palette.OnSignalAlert, palette.SignalAlert, 4.5, $"{(palette.IsDark ? "Dark" : "Light")} OnSignalAlert");
            VerifyContrast(palette.HeaderBarInk, palette.HeaderBarFill, 7.0, $"{(palette.IsDark ? "Dark" : "Light")} HeaderBar");
        }

        var degenerate = RhineGeometries.ChamferedRect(0, 0, 8, 8, 8, 8);
        var oversized = RhineGeometries.ChamferedRect(20, 10, 50, 50, 50, 50);
        if (!degenerate.IsEmpty() || oversized.Bounds.Width > 20 || oversized.Bounds.Height > 10)
            throw new InvalidOperationException("Rhine chamfer geometry bounds failed.");

        var panel = new RhinePanel { Width = 120, Height = 44, ShowCornerTicks = true, ShowHatch = true };
        panel.Measure(new System.Windows.Size(120, 44));
        panel.Arrange(new System.Windows.Rect(0, 0, 120, 44));
        var button = new RhineButton { Content = "TEST", Tone = RhineButtonTone.PrimaryAmber, Selected = true };
        button.ApplyPalette(RhinePalette.TerminalDark);
        button.Measure(new System.Windows.Size(120, 36));
        button.Arrange(new System.Windows.Rect(0, 0, 120, 36));

        var foreground = WindowEventListener.ForegroundWindow;
        using var overlay = new SmokeOverlay { Bounds = new(40, 40, 160, 48), Opacity = 0 };
        overlay.Show();
        System.Windows.Forms.Application.DoEvents();
        using var capture = new Bitmap(overlay.Width, overlay.Height);
        overlay.DrawToBitmap(capture, new Rectangle(Point.Empty, overlay.Size));
        overlay.Close();

        var artifacts = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../artifacts"));
        Directory.CreateDirectory(artifacts);
        foreach (var dark in new[] { false, true })
        {
            RhineTheme.SetOverrideForChecks(dark ? RhinePalette.TerminalDark : RhinePalette.ClinicalLight);
            var tag = dark ? "dark" : "light";
            using var wheel = new OperationWheelOverlay { Opacity = 0 };
            wheel.Present(new(300, 300), new("Synthetic", true, new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), 96),
            [
                ("指定换位", true), ("与主窗互换", true), ("投放到另屏", true),
                ("加入平铺", true), ("切换策略", true), ("撤销", false)
            ]);
            wheel.Track(new(300, 220));
            using var wheelImg = new Bitmap(wheel.Width, wheel.Height);
            wheel.DrawToBitmap(wheelImg, new Rectangle(Point.Empty, wheel.Size));
            wheelImg.Save(Path.Combine(artifacts, $"rhine-wheel-{tag}.png"));
            wheel.Hide();

            using var drop = new DropOutlineOverlay { Opacity = 0 };
            drop.Present(new(80, 80, 440, 280), "DROP // FLOAT");
            using var dropImg = new Bitmap(drop.Width, drop.Height);
            drop.DrawToBitmap(dropImg, new Rectangle(Point.Empty, drop.Size));
            dropImg.Save(Path.Combine(artifacts, $"rhine-drop-{tag}.png"));
            drop.Hide();

            using var hud = new NavigationHud { Opacity = 0 };
            hud.Present(caption: "PAGE [0, 0] · 视窗平移", workArea: new(0, 0, 1920, 1040), effectiveDpi: 96);
            using var hudImg = new Bitmap(hud.Width, hud.Height);
            hud.DrawToBitmap(hudImg, new Rectangle(Point.Empty, hud.Size));
            hudImg.Save(Path.Combine(artifacts, $"rhine-hud-{tag}.png"));
            hud.Hide();

            var ovCam = new Camera2D(new(-160, 40), new(1920, 1080));
            CanvasWindow[] ovWindows =
            [
                new(Guid.NewGuid(), "RHINE-CORE // CODE.EXE", new(new(-720, 20), new(640, 460))),
                new(Guid.NewGuid(), "RESEARCH-LAB // DOCS", new(new(40, 20), new(820, 560))),
                new(Guid.NewGuid(), "TELEMETRY // LOGS", new(new(960, -280), new(560, 620)))
            ];
            var ovModel = new SpatialOverviewSession(ovWindows, ovCam, new(1280, 760), ovWindows[1].Id);
            using var ovHost = new SmokeForm { ClientSize = new(1280, 760), ShowInTaskbar = false };
            using var ovScene = new SpatialOverviewScene(ovModel, ovCam.Position, ovCam.ViewportSize, [new(new(0, 0), ovCam.ViewportSize)], synthetic: true) { Dock = DockStyle.Fill };
            ovHost.Controls.Add(ovScene);
            _ = ovScene.Handle;
            ovScene.SetWorkspaces([new(Guid.NewGuid(), "工作台 ALPHA", new(0, 0)), new(Guid.NewGuid(), "档案库 BETA", new(1200, -400))]);
            ovScene.SetPageCells([new(new(new(-800, -400), new(1920, 1080)), "PAGE-00", new(-800, -400), 0), new(new(new(1120, -400), new(1920, 1080)), "PAGE-01", new(1120, -400), 1)]);
            ovScene.SetTiling([new(new(40, 20), new(820, 560))]);
            ovScene.EnsureLayout();
            ovScene.RefreshWindows();
            ovScene.Seek(1);
            File.WriteAllBytes(Path.Combine(artifacts, $"rhine-overview-{tag}.png"), ovScene.RenderSyntheticPng());

            using var focusLock = new FocusLockOverlay { Opacity = 0 };
            using var lockImg = focusLock.RenderPreviewBitmap(new(460, 280), phosphor: dark, label: dark ? "LOCK // CYCLE" : "LOCK // TILE", previewProgress: 0.25f);
            lockImg.Save(Path.Combine(artifacts, $"rhine-focus-lock-{tag}.png"));

            using var folderBacking = new TileFolderBacking { Opacity = 0 };
            using var backingImg = folderBacking.RenderPreviewBitmap(new(480, 320), tabs: 4);
            backingImg.Save(Path.Combine(artifacts, $"rhine-folder-backing-{tag}.png"));
        }
        RhineTheme.SetOverrideForChecks(null);

        VerifyAudioEngine();
        VerifyTransitionsAndLayers();
        VerifyPrologueLifecycle();
        VerifySettingsTabHeaders(artifacts);

        var workspace = new CanvasWorkspace(new(1280, 720));
        foreach (var populated in new[] { false, true })
        {
            if (populated) workspace.UpsertWindow(new(Guid.NewGuid(), "Synthetic compact map", new(new(-500, 30), new(640, 480))));
            foreach (var sz in new[] { new System.Windows.Size(65, 65), new(96, 72), new(72, 96), new(432, 80), new(80, 432), new(432, 64), new(432, 300) })
            {
                var radar = new RhineRadarPreview { Width = sz.Width, Height = sz.Height };
                radar.BindWorkspace(workspace);
                radar.EnsureProjectionForCheck(sz);
                radar.Measure(sz);
                radar.Arrange(new System.Windows.Rect(0, 0, sz.Width, sz.Height));
                if (sz.Width > 64 && sz.Height > 64 && (radar.CurrentProjection is null || !double.IsFinite(radar.CurrentProjection.Scale)))
                    throw new InvalidOperationException("Compact radar projection is unavailable.");
            }
        }

        if (WindowEventListener.ForegroundWindow != foreground)
            throw new InvalidOperationException("Layered overlay took foreground during presentation.");

        Console.WriteLine("PASS Rhine Lab design tokens meet WCAG AA/AAA contrast, audio PCM synthesis + portals/line-art/transitions/lock overlays pass, and desktop overlays remain non-activating");
    }

    private static void VerifyAudioEngine()
    {
        var previousMute = RhineAudioEngine.MutedForChecks;
        RhineAudioEngine.MutedForChecks = true;
        try
        {
            foreach (var cue in Enum.GetValues<RhineAudioCue>())
            {
                var silent = RhineAudioEngine.SynthesizeSamples(cue, 0.0);
                if (silent.Length == 0 || silent.Any(sample => sample != 0))
                    throw new InvalidOperationException($"Audio volume=0 was not silent for {cue}.");

                var low = RhineAudioEngine.SynthesizeSamples(cue, 0.25);
                var high = RhineAudioEngine.SynthesizeSamples(cue, 0.85);
                if (low.Length == 0 || high.Length != low.Length)
                    throw new InvalidOperationException($"Invalid PCM buffer length for {cue}.");
                if (Math.Abs((int)high[0]) > 1500 || Math.Abs((int)high[^1]) > 1500)
                    throw new InvalidOperationException($"Audio waveform has unattenuated boundary click for {cue}.");

                var rmsLow = Math.Sqrt(low.Average(s => (double)s * s));
                var rmsHigh = Math.Sqrt(high.Average(s => (double)s * s));
                if (rmsHigh <= rmsLow)
                    throw new InvalidOperationException($"Audio RMS failed monotonic volume scaling for {cue}.");

                RhineAudioEngine.Play(cue);
            }
        }
        finally { RhineAudioEngine.MutedForChecks = previousMute; }
    }

    private static void VerifyTransitionsAndLayers()
    {
        var palette = RhinePalette.TerminalDark;
        var adorner = new RhineTransitionOverlay();
        var size = new System.Windows.Size(960, 640);
        foreach (var kind in Enum.GetValues<TransitionEffectKind>())
        {
            adorner.Play(kind, palette, allowAnimation: true, duration: 240);
            adorner.Measure(size);
            adorner.Arrange(new System.Windows.Rect(0, 0, size.Width, size.Height));
            adorner.Stop();
            if (adorner.Visibility != System.Windows.Visibility.Collapsed)
                throw new InvalidOperationException($"Transition overlay did not stop cleanly for {kind}.");
        }

        var fallback = WallpaperPortalLayer.CreateOpticalFallbackTexture(palette);
        if (fallback.PixelWidth < 64 || fallback.PixelHeight < 36)
            throw new InvalidOperationException("Wallpaper portal fallback texture too small.");
        var mosaic = WallpaperPortalLayer.BuildPixelatedSource(fallback, 52, 30);
        if (mosaic.PixelWidth != 52 || mosaic.PixelHeight != 30)
            throw new InvalidOperationException("Wallpaper portal mosaic downsample dimensions mismatch.");

        var portalLayer = new WallpaperPortalLayer();
        portalLayer.Update(size, palette, portalsEnabled: true, fallback, new System.Windows.Rect(240, 140, 360, 220));
        if (portalLayer.Children.Count == 0)
            throw new InvalidOperationException("Wallpaper portal layer rendered no cutouts.");
        portalLayer.Update(size, RhinePalette.CreateHighContrast(), portalsEnabled: true, fallback, null);
        if (portalLayer.Children.Count != 0)
            throw new InvalidOperationException("Wallpaper portal layer should clear under HighContrast.");
    }

    private static void VerifyPrologueLifecycle()
    {
        using var prologue = new AuthorizationPrologueOverlay { Opacity = 0 };
        prologue.Dispose();
    }

    private static void VerifySettingsTabHeaders(string artifacts)
    {
        using var dlg = new NavigationSettingsDialog(new(wheelDistance: 240), showWithoutActivation: true) { Opacity = 0 };
        dlg.Show();
        System.Windows.Forms.Application.DoEvents();
        using var bmp = new Bitmap(dlg.Width, dlg.Height);
        dlg.DrawToBitmap(bmp, new Rectangle(Point.Empty, dlg.Size));
        bmp.Save(Path.Combine(artifacts, "rhine-nav-tabs.png"));

        var tabs = dlg.Controls.OfType<TabControl>().FirstOrDefault()
            ?? throw new InvalidOperationException("NavigationSettingsDialog is missing its TabControl.");
        if (tabs.TabCount < 2 || tabs.SelectedIndex != 0)
            throw new InvalidOperationException("NavigationSettingsDialog initial tab state mismatch.");
        var tab1 = tabs.GetTabRect(1);
        var origin = dlg.PointToClient(tabs.PointToScreen(tab1.Location));
        var hasInk = false;
        var bg = RhineTheme.Current.CanvasBackdropSolid;
        for (var y = Math.Max(0, origin.Y + 4); y < Math.Min(bmp.Height, origin.Y + tab1.Height - 4); y++)
        for (var x = Math.Max(0, origin.X + 4); x < Math.Min(bmp.Width, origin.X + tab1.Width - 4); x++)
        {
            var px = bmp.GetPixel(x, y);
            if (Math.Abs(px.R - bg.R) + Math.Abs(px.G - bg.G) + Math.Abs(px.B - bg.B) > 24) { hasInk = true; break; }
        }
        if (!hasInk)
            throw new InvalidOperationException("Second tab header was erased while the first tab was selected.");
        dlg.Hide();
    }

    private static void VerifyContrast(Color fg, Color bg, double minimum, string label)
    {
        var ratio = new Rgb(fg.R, fg.G, fg.B).Contrast(new(bg.R, bg.G, bg.B));
        if (ratio < minimum)
            throw new InvalidOperationException($"Rhine palette contrast too low for {label}: {ratio:F2} < {minimum:F2}");
    }

    private sealed class SmokeForm : Form { protected override bool ShowWithoutActivation => true; }

    private sealed class SmokeOverlay() : LayeredOverlayForm(mouseTransparent: true)
    {
        protected override void PaintOverlay(Graphics graphics, Size size)
        {
            var p = Palette;
            RhineGdiPrimitives.DrawChamferedSurface(graphics, new(1, 1, size.Width - 2, size.Height - 2),
                p.SurfaceGlass, p.SignalAmber, 6f, 1.5f, p.SignalAmber);
        }
    }
}
