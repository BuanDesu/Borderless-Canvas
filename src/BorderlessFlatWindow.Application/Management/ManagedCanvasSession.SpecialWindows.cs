using BorderlessFlatWindow.Application.Discovery;

namespace BorderlessFlatWindow.Application.Management;

public sealed partial class ManagedCanvasSession
{
    private sealed record PendingRestore(Guid Id, DateTimeOffset Deadline, bool Activate);
    private PendingRestore? restoringWindow;

    public bool IsOverviewTarget(InspectedWindow entry)
    {
        if (!IsRunning || entry.Id is not { } id || !managed.TryGetValue(id, out var state) || state.Identity != entry.Observation.Identity) return false;
        if (pageWindows.ContainsKey(id) && !entry.Observation.IsMinimized) return true;
        return state.Minimized
            ? entry.Admission.Reason == WindowExclusionReason.Minimized || entry.Admission.IsAdmitted
            : !state.Suspended && entry.Admission.IsAdmitted;
    }

    private bool RestoreForFocus(Managed state, DateTimeOffset now, bool activate)
    {
        if (!state.Minimized || HasPending)
        {
            Message = "请等待当前操作完成，或先在应用中恢复普通窗口。";
            return false;
        }
        busy = true;
        try
        {
            activation = cycleTarget = null;
            CancelCameraTransition();
            if (!motion.RequestRestore(recovery!, state.RecoveryId))
            { Message = "Windows 未接受恢复请求。可从任务栏打开该窗口。"; return false; }
            ThrowIfClosing();
            restoringWindow = new(state.Id, now.AddMilliseconds(1500), activate);
            Message = "正在确认最小化窗口已恢复…";
            return true;
        }
        catch (Exception error) when (IsExpected(error))
        { PauseInternal($"窗口恢复失败，已暂停画布：{error.Message}"); return false; }
        finally { ExitBusy(); }
    }

    private bool IsFullScreen(WindowObservation observation, Managed? state = null)
    {
        if (observation.HasCaption == true || observation.Bounds is not { } bounds || state?.Desired?.ToRectD() == bounds) return false;
        foreach (var monitor in layout.Monitors)
            if (bounds == monitor.Bounds.ToRectD()) return true;
        return false;
    }

    private bool IsTemporarilyUnavailable(WindowObservation observation, Managed? state = null)
        => !observation.IsVisible || observation.IsMinimized || observation.IsMaximized || IsFullScreen(observation, state);

    private void RememberTemporaryState(Managed state, InspectedWindow entry, DateTimeOffset now)
    {
        if (projectionHandoff?.Window == state.Id) projectionHandoff = null;
        if (!state.Suspended && (state.Clip is not null || state.RegionPending))
        {
            if (recovery?.RestoreWindowRegion(state.RecoveryId) != true)
                throw new InvalidOperationException("窗口状态变化后未能恢复原裁切区域。");
            state.Clip = null;
            state.RegionPending = false;
        }
        if (!state.Suspended) InvalidateArrangementFor(state.Id);
        state.Suspended = true;
        // Only a registered, otherwise admissible minimized window can be restored explicitly.
        state.Minimized = entry.Admission.Reason == WindowExclusionReason.Minimized && !entry.Observation.IsTopMost && !entry.Observation.IsMaximized;
        state.Deadline = null;
        state.Crossing = null;
        state.Expected.Clear();
        if (focusMotion?.Target == state.Id) CancelCameraTransition();
        if (activation == state.Id) activation = null;
        if (restoringWindow is { } restore && restore.Id == state.Id && now >= restore.Deadline)
        {
            restoringWindow = null;
            Message = "最小化窗口未在期限内确认，可从任务栏恢复后重试。";
        }
    }
}
