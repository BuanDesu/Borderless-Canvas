using System.Runtime.InteropServices;
using BorderlessFlatWindow.Application.Overview;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation;
using BorderlessFlatWindow.Windows;

namespace BorderlessFlatWindow.App;

internal sealed partial class SpatialOverviewForm
{
    private readonly bool animateEntrance;
    private bool entering, exiting;
    private double entranceProgress;
    private long entranceStarted;
    private OverviewPreviewSource? entranceSource;
    private PreviewCard[]? animationCards;
    private bool overviewShown, desiredOpen = true, reversibleClose, reusedScene;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        PerformLayout();
        PrepareSceneEntrance();
    }

    private void CompleteEntrance()
    {
        scene?.Seek(1);
        scene?.ShowFocusImage(false);
        entranceProgress = 1;
        entering = false;
        animationCards = null;
        RefreshPreviews();
        WriteMotionMetrics();
        if (!showWithoutActivation) scene?.FocusSearch();
    }

    internal void ToggleOverview(long capturedTimestamp = 0)
    {
        if (!canConfirm || model.Status != OverviewStatus.Open) return;
        requestTimestamp = capturedTimestamp > 0 ? capturedTimestamp : System.Diagnostics.Stopwatch.GetTimestamp();
        desiredOpen = !desiredOpen;
        if (!overviewShown) return;
        if (!desiredOpen) { reversibleClose = true; Close(); return; }
        if (!exiting || !reversibleClose) return;
        exiting = false; entering = true; reusedScene = true;
        entranceStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        motionSamples.Clear(); motionTimes.Clear();
        scene?.Retarget(true, 220);
    }

    private bool RefreshReturnImage()
    {
        if (entranceSource is not { } source || scene is null || previews?.States.GetValueOrDefault(source.Id) != PreviewState.Preview
            || displayCards.FirstOrDefault(card => card.Id == source.Id)?.ContentBounds is not { } area) return false;
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var identity = new BorderlessFlatWindow.Application.Discovery.NativeWindowIdentity(Handle, (uint)Environment.ProcessId, process.StartTime.ToFileTimeUtc());
        var expected = new PixelRect(Left, Top, Right, Bottom);
        var crop = new PixelRect(Left + area.Left, Top + area.Top, Left + area.Right, Top + area.Bottom);
        if (!DesktopCropEligibility.IsUnobscuredRegion(identity, expected, crop)) return false;
        using var image = FrostedBackdrop.CaptureRaw(new(crop.Left, crop.Top, crop.Width, crop.Height));
        if (image is null || !DesktopCropEligibility.IsUnobscuredRegion(identity, expected, crop)) return false;
        scene.ReplaceFocusImage(image);
        return true;
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        if (entering && !char.IsControl(e.KeyChar))
        {
            CompleteEntrance();
            scene?.AppendSearch(e.KeyChar.ToString());
            e.Handled = true;
        }
        base.OnKeyPress(e);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, out int enabled, uint flags);
}
