using System.ComponentModel;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Windows;

namespace BorderlessFlatWindow.App;

internal sealed partial class MainForm
{
    private readonly DesktopLifecycleQueue desktopChanges = new();
    private readonly System.Windows.Forms.Timer displayRefreshRetry = new() { Interval = 250 };
    private int displayRefreshAttempts;
    private DesktopSessionNotifications? sessionNotifications;
    private bool desktopChangeScheduled, processingDesktopChange, nativeOwnerDisabled;
    private bool desktopLifecycleStopped;
    private long desktopHandleGeneration;
    private string? sessionNotificationWarning;
    private int appliedDesktopBatches;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        nativeOwnerDisabled = !Enabled;
        EnsureSessionNotifications(); ScheduleDesktopChange();
    }
    protected override void OnHandleDestroyed(EventArgs e)
    {
        sessionNotifications?.Dispose(); sessionNotifications = null;
        desktopHandleGeneration++; desktopChangeScheduled = false;
        base.OnHandleDestroyed(e);
    }
    private void EnsureSessionNotifications()
    {
        if (desktopLifecycleStopped || showWithoutActivation || !IsHandleCreated || IsDisposed || Disposing || sessionNotifications is not null) return;
        try
        {
            sessionNotifications = new(Handle);
            if (sessionNotificationWarning is { } previous) management?.ClearEnvironmentWarning(previous);
            sessionNotificationWarning = null;
        }
        catch (Win32Exception error)
        {
            sessionNotificationWarning = $"会话或电源通知未启用（{error.NativeErrorCode}）。睡眠或锁屏前请先暂停画布，可重新打开面板重试。";
            management?.ReportEnvironmentWarning(sessionNotificationWarning);
        }
    }
    private void QueueDesktopChange(DesktopLifecycleSignal signal)
    {
        if (desktopLifecycleStopped || IsDisposed || Disposing) return;
        desktopChanges.Request(signal);
        pendingShortcutLaunches.Clear();
        if (signal is DesktopLifecycleSignal.SessionLocked or DesktopLifecycleSignal.SessionDisconnected or DesktopLifecycleSignal.PowerSuspending) systemInteractionSuspended = true;
        else if (signal is DesktopLifecycleSignal.SessionUnlocked or DesktopLifecycleSignal.SessionConnected or DesktopLifecycleSignal.PowerResumed) systemInteractionSuspended = false;
        management?.SetDesktopTransitionPending(true);
        if (pendingManagerTarget is not (null or ManagerTarget.Exit))
        { pendingManagerTarget = null; management?.SetPanelActionPending(false); }
        ScheduleDesktopChange();
    }
    private void ScheduleDesktopChange()
    {
        if (desktopLifecycleStopped || !desktopChanges.HasWork || desktopChangeScheduled || processingDesktopChange || nativeOwnerDisabled
            || management is null || !management.CanApplyDesktopTransition || !IsHandleCreated || IsDisposed || Disposing
            || OwnedForms.Any(form => form.Visible && form.Modal)) return;
        desktopChangeScheduled = true; var generation = desktopHandleGeneration;
        BeginInvoke(() =>
        {
            if (generation != desktopHandleGeneration) return;
            desktopChangeScheduled = false;
            if (desktopLifecycleStopped || IsDisposed || Disposing || nativeOwnerDisabled || !management.CanApplyDesktopTransition || OwnedForms.Any(form => form.Visible && form.Modal)) return;
            if (desktopChanges.Begin() is not { } work) return;
            processingDesktopChange = true;
            try
            {
                // A per-window DPI notification can just mean the panel crossed an unchanged desktop.
                if (work.Signals.Any(signal => signal is not (DesktopLifecycleSignal.DpiChanged or DesktopLifecycleSignal.DisplayChanged)))
                    management.Pause(work.PauseReason);
                if (work.RequiresRefresh)
                {
                    EnsureSessionNotifications();
                    if (displays.RefreshDisplays()) StopDisplayRefreshRetry();
                    else { displayRefreshAttempts = 8; displayRefreshRetry.Start(); }
                    RefreshCatalog();
                }
                appliedDesktopBatches++;
            }
            catch (Exception error) when (error is Win32Exception or InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
            { management.InvalidateDisplay($"系统状态检查未完成；请重新检查设备后再开始：{error.Message}"); }
            finally
            {
                desktopChanges.Complete(work); processingDesktopChange = false;
                if (!IsDisposed && !Disposing)
                {
                    UpdateDesktopTransitionGate();
                }
            }
        });
    }

    private void RetryDisplayRefresh()
    {
        if (desktopLifecycleStopped || displayRefreshAttempts == 0 || processingDesktopChange || desktopChanges.HasWork
            || nativeOwnerDisabled || !management.CanApplyDesktopTransition) return;
        // Some hardware broadcasts arrive between two inconsistent native snapshots.
        // Keep the canvas paused and the input gate closed until a stable read or bounded exhaustion.
        processingDesktopChange = true;
        try
        {
            displayRefreshAttempts--;
            if (displays.RefreshDisplays())
            {
                StopDisplayRefreshRetry();
                RefreshCatalog();
            }
            else if (displayRefreshAttempts <= 0) StopDisplayRefreshRetry();
        }
        finally
        {
            processingDesktopChange = false;
            if (!IsDisposed && !Disposing) UpdateDesktopTransitionGate();
        }
    }

    private void StopDisplayRefreshRetry()
    {
        displayRefreshAttempts = 0;
        displayRefreshRetry.Stop();
    }

    private void UpdateDesktopTransitionGate()
    {
        var pending = desktopChanges.HasWork || displayRefreshAttempts > 0;
        management.SetDesktopTransitionPending(pending);
        if (!pending && snapshot is not null) management.Observe(snapshot, WindowEventListener.ForegroundWindow);
        ScheduleDesktopChange();
    }

    private void HandleDesktopMessage(ref Message message)
    {
        if (desktopLifecycleStopped) return;
        if (message.Msg == 0x000A)
        {
            nativeOwnerDisabled = message.WParam == 0;
            management.HostInteractionChanged();
            UpdateTrayState();
            if (!nativeOwnerDisabled) { ScheduleDesktopChange(); TryScheduleManagerAction(); }
        }
        if (DesktopSessionNotifications.TryRead(message.Msg, unchecked((nuint)message.WParam), out var signal))
        { QueueDesktopChange(signal); if (message.Msg == 0x0218) message.Result = 1; }
    }
    private void StopDesktopLifecycle()
    {
        if (desktopLifecycleStopped) return;
        desktopLifecycleStopped = true; desktopHandleGeneration++; desktopChangeScheduled = false;
        displayRefreshRetry.Dispose();
        sessionNotifications?.Dispose(); sessionNotifications = null;
    }
}
