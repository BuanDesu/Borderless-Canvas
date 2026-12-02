using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BorderlessFlatWindow.Application.Overview;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.Controls;
using BorderlessFlatWindow.Presentation.DesignSystem;
using Image = System.Windows.Controls.Image;
using Point = System.Windows.Point;
using SystemColors = System.Windows.SystemColors;

namespace BorderlessFlatWindow.Presentation;

public sealed partial class SpatialOverviewView
{
    public void SetWorkspaces(IEnumerable<SceneWorkspace> workspaces)
    {
        cards.Children.Clear();
        workspaceScreens.Clear();
        sliceIds.Clear();

        var highContrast = palette.IsHighContrast || SystemParameters.HighContrast;
        var p = highContrast ? RhinePalette.CreateHighContrast() : palette;

        foreach (var workspace in workspaces)
        {
            var column = new StackPanel { Width = 148, Margin = new(8, 2, 8, 2) };
            var selected = workspace.Position == SelectedView.Position;

            var casing = new RhinePanel
            {
                Elevation = selected ? 3 : 2,
                ChamferTopLeft = 2,
                ChamferTopRight = 8,
                ChamferBottomRight = 2,
                ChamferBottomLeft = 2,
                CustomFill = p.SurfaceElevated.ToMedia(),
                CustomBorder = (selected ? p.SignalAmberBright : p.StructureBorder).ToMedia(),
                BorderStrokeThickness = selected ? 1.8 : 1.0,
                LeftStripeColor = (selected ? p.SignalAmberBright : p.SignalPhosphor).ToMedia()
            };

            var screen = new Border
            {
                Width = 128,
                Height = 68,
                Margin = new(6, 5, 6, 5),
                Background = highContrast ? SystemColors.WindowBrush : p.WellBacking.ToBrush(),
                BorderBrush = highContrast ? SystemColors.WindowTextBrush : (selected ? p.SignalAmberBright : p.StructureBorderStrong).ToBrush(),
                BorderThickness = new Thickness(1),
                ClipToBounds = true
            };
            var image = new Image { Source = wallpaper, Stretch = Stretch.Uniform };
            screen.Child = image;
            casing.Children.Add(screen);

            var indexBar = new Border
            {
                Height = 2,
                Margin = new(0, 3, 0, 2),
                Background = (selected ? p.SignalAmberBright : p.StructureBorder).ToBrush()
            };
            var label = new TextBlock
            {
                Text = workspace.Name,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontFamily = RhineTheme.PrimaryMediaFont,
                FontSize = 12,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = highContrast ? SystemColors.WindowTextBrush : p.InkPrimary.ToBrush(),
                Margin = new(2, 0, 2, 0),
                ToolTip = workspace.Name
            };

            column.Children.Add(casing);
            column.Children.Add(indexBar);
            column.Children.Add(label);
            if (workspace.Id is not null)
            {
                label.ToolTip = workspace.Members is { } count
                    ? $"{workspace.Name} · {count} 个窗口 · 打开并复原"
                    : $"{workspace.Name} · 仅位置 · 可更新布局";
            }

            column.MouseRightButtonUp += (_, e) =>
            {
                if (workspace.Id is not { } id) return;
                var pt = e.GetPosition(root);
                WorkspaceMenuRequested?.Invoke(id, new((int)(pt.X * scale), (int)(pt.Y * scale)));
                e.Handled = true;
            };

            void Open()
            {
                if (workspace.Id is { } id && WorkspaceOpenRequested is { } request)
                    request(id);
                else
                    WorkspaceRequested?.Invoke(workspace.Position);
            }
            var card = new SceneCard(Open) { Child = column, Focusable = true, Cursor = Cursors.Hand };
            card.MouseLeftButtonDown += (_, e) => { Open(); e.Handled = true; };
            var idleBorder = casing.CustomBorder;
            var idleThickness = casing.BorderStrokeThickness;
            card.GotKeyboardFocus += (_, _) =>
            {
                var currentPalette = palette.IsHighContrast || SystemParameters.HighContrast ? RhinePalette.CreateHighContrast() : palette;
                casing.CustomBorder = currentPalette.SignalAmberBright.ToMedia();
                casing.BorderStrokeThickness = 2.0;
                card.BringIntoView();
            };
            card.LostKeyboardFocus += (_, _) =>
            {
                casing.CustomBorder = idleBorder;
                casing.BorderStrokeThickness = idleThickness;
            };
            card.KeyDown += (_, e) =>
            {
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (Keyboard.Modifiers == ModifierKeys.None && key is Key.Enter or Key.Space)
                {
                    Open();
                    e.Handled = true;
                }
                else if (workspace.Id is { } id && (key == Key.Apps && Keyboard.Modifiers == ModifierKeys.None
                    || key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift))
                {
                    var pt = casing.TranslatePoint(new Point(casing.ActualWidth / 2, casing.ActualHeight), root);
                    WorkspaceMenuRequested?.Invoke(id, new((int)(pt.X * scale), (int)(pt.Y * scale)));
                    e.Handled = true;
                }
            };

            AutomationProperties.SetName(card, "工作区 " + workspace.Name);
            if (label.ToolTip is string description) AutomationProperties.SetHelpText(card, description);
            workspaceScreens.Add(new(workspace, screen, casing, indexBar, label));
            cards.Children.Add(card);
        }

        scroll.Visibility = workspaceScreens.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        root.UpdateLayout();
        LayoutScene();
    }

    private void RefreshWorkspaceTheme()
    {
        var highContrast = palette.IsHighContrast || SystemParameters.HighContrast;
        var p = highContrast ? RhinePalette.CreateHighContrast() : palette;
        foreach (var item in workspaceScreens)
        {
            var selected = item.Workspace.Position == SelectedView.Position;
            item.Casing.Elevation = selected ? 3 : 2;
            item.Casing.ApplyPalette(p);
            item.Casing.CustomFill = p.SurfaceElevated.ToMedia();
            item.Casing.CustomBorder = (selected ? p.SignalAmberBright : p.StructureBorder).ToMedia();
            item.Casing.LeftStripeColor = (selected ? p.SignalAmberBright : p.SignalPhosphor).ToMedia();
            item.Screen.Background = highContrast ? SystemColors.WindowBrush : p.WellBacking.ToBrush();
            item.Screen.BorderBrush = highContrast ? SystemColors.WindowTextBrush : (selected ? p.SignalAmberBright : p.StructureBorderStrong).ToBrush();
            item.IndexBar.Background = (selected ? p.SignalAmberBright : p.StructureBorder).ToBrush();
            item.Label.Foreground = highContrast ? SystemColors.WindowTextBrush : p.InkPrimary.ToBrush();
        }
    }

    public void SetWallpaper(Bitmap bitmap, RectD? backgroundFraction = null, bool includeBackdrop = true)
    {
        wallpaper = Upload(bitmap);
        foreach (var item in workspaceScreens) ((Image)item.Screen.Child).Source = wallpaper;
        if (!includeBackdrop) return;
        if (backgroundFraction is { } f)
        {
            var left = Math.Clamp((int)Math.Round(f.Position.X * wallpaper.PixelWidth), 0, wallpaper.PixelWidth - 1);
            var top = Math.Clamp((int)Math.Round(f.Position.Y * wallpaper.PixelHeight), 0, wallpaper.PixelHeight - 1);
            var width = Math.Clamp((int)Math.Round(f.Size.Width * wallpaper.PixelWidth), 1, wallpaper.PixelWidth - left);
            var height = Math.Clamp((int)Math.Round(f.Size.Height * wallpaper.PixelHeight), 1, wallpaper.PixelHeight - top);
            var cropped = new System.Windows.Media.Imaging.CroppedBitmap(wallpaper, new(left, top, width, height));
            cropped.Freeze();
            blurred.Source = cropped;
        }
        else blurred.Source = wallpaper;
        UpdateAtmosphere();
    }

    public IReadOnlyList<ScenePreview> PreviewLayout()
    {
        var result = new List<ScenePreview>();
        foreach (var window in model.Windows.OrderBy(w => model.SelectedId == w.Id))
        {
            if (!mapAreas.TryGetValue(window.Id, out var r)) continue;
            var area = Pixels(r);
            var invalid = area is not { } box || box.Left < 0 || box.Top < 0 || box.Right > map.ActualWidth * scale || box.Bottom > map.ActualHeight * scale;
            result.Add(new(window.Id, window.Id, invalid ? null : area, !model.IsMatch(window.Id) ? PreviewState.Unmatched : invalid ? PreviewState.TooSmall : null));
        }

        var scrollOrigin = scroll.TranslatePoint(new Point(), root);
        var clipping = TryPixels(scrollOrigin.X * scale, scrollOrigin.Y * scale,
            (scrollOrigin.X + scroll.ViewportWidth) * scale, (scrollOrigin.Y + scroll.ViewportHeight) * scale);
        if (clipping is not { } clip) return result;

        foreach (var item in workspaceScreens)
        {
            var pt = item.Screen.TranslatePoint(new Point(2, 2), root);
            var candidate = TryPixels(pt.X * scale, pt.Y * scale,
                (pt.X + item.Screen.ActualWidth - 4) * scale, (pt.Y + item.Screen.ActualHeight - 4) * scale);
            if (candidate is not { } frame || !clip.Contains(frame)) continue;

            if (independentViewports)
            {
                var offset = SelectedViewport < canvasOffsets.Count ? canvasOffsets[SelectedViewport] : PointD.Zero;
                var savedView = new RectD(item.Workspace.Position + offset, SelectedView.Size);
                foreach (var window in model.Windows)
                {
                    if (ViewportPreview.Project(window.Bounds, savedView, frame, savedView) is not { } slice) continue;
                    var key = (item.Workspace.Id ?? Guid.Empty, window.Id, SelectedViewport);
                    if (!sliceIds.TryGetValue(key, out var id)) sliceIds[key] = id = Guid.NewGuid();
                    result.Add(new(id, window.Id, slice.Destination, null, slice.SourceFraction, item.Workspace.Id ?? Guid.Empty));
                }
                continue;
            }

            foreach (var window in model.Windows)
            for (var monitor = 0; monitor < monitorOffsets.Length; monitor++)
            {
                var area = monitorOffsets[monitor];
                if (ViewportPreview.Project(window.Bounds, new(item.Workspace.Position, viewport), frame, new(item.Workspace.Position + area.Position, area.Size)) is not { } slice) continue;
                var key = (item.Workspace.Id ?? Guid.Empty, window.Id, monitor);
                if (!sliceIds.TryGetValue(key, out var id)) sliceIds[key] = id = Guid.NewGuid();
                result.Add(new(id, window.Id, slice.Destination, null, slice.SourceFraction, item.Workspace.Id ?? Guid.Empty));
            }
        }
        return result;
    }

    public PixelRect? FocusDestination(Guid id) => mapAreas.TryGetValue(id, out var bounds) ? Pixels(bounds) : null;
    private static PixelRect? Pixels(RectD r) => TryPixels(r.Position.X, r.Position.Y, r.Right, r.Bottom);
    private static PixelRect? TryPixels(double left, double top, double right, double bottom)
    {
        left = Math.Ceiling(left); top = Math.Ceiling(top); right = Math.Floor(right); bottom = Math.Floor(bottom);
        if (!double.IsFinite(left + top + right + bottom) || left < int.MinValue || top < int.MinValue || right > int.MaxValue || bottom > int.MaxValue
            || right <= left || bottom <= top || right - left > int.MaxValue || bottom - top > int.MaxValue) return null;
        return new((int)left, (int)top, (int)right, (int)bottom);
    }
}
