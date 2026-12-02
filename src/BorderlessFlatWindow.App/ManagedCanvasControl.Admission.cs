using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Presentation.Views;

namespace BorderlessFlatWindow.App;

internal sealed partial class ManagedCanvasControl
{
    private readonly RuntimeAdmissionTracker admissionTracker = new();
    private readonly System.Windows.Forms.Timer admissionTimer = new() { Interval = 220 };
    private readonly HashSet<nint> admissionDestroyedHints = [];
    private readonly HashSet<Guid> checkedCandidateIds = [];
    private bool admissionIdentityGap;
    private bool automaticAdmissionChecked = true;
    private Guid? selectedCandidateId;
    private IReadOnlyList<TerminalCandidateEntry> candidateEntries = [];

    internal IReadOnlyList<TerminalCandidateEntry> CandidateEntries => candidateEntries;
    internal bool AutomaticAdmissionChecked => automaticAdmissionChecked;

    private void InitializeAdmissionControls()
    {
        admissionTimer.Tick += (_, _) => AddAutomaticWindows();
    }

    internal void SetAutomaticAdmission(bool enabled)
    {
        if (automaticAdmissionChecked == enabled) return;
        automaticAdmissionChecked = enabled;
        SavePreferences();
        admissionTimer.Stop();
        if (WorkspaceRestoring) { admissionTimer.Stop(); return; }
        if (!automaticAdmissionChecked || session?.IsRunning != true) { RefreshState(); return; }
        if (reading || session.IsBusy) { automaticAdmissionChecked = false; RefreshState(); return; }
        try
        {
            reading = true; EndNavigationForEditing(); lastSnapshot = catalog.Inspect();
            if (IsDisposed || Disposing) return;
            session.Observe(lastSnapshot, BorderlessFlatWindow.Windows.WindowEventListener.ForegroundWindow, DateTimeOffset.UtcNow);
            ResetAutomaticAdmission(lastSnapshot);
        }
        catch (Exception exception) when (Expected(exception)) { automaticAdmissionChecked = false; notice = $"未开启自动接入：{exception.Message}"; }
        finally { reading = false; if (!IsDisposed && !Disposing) RefreshState(); }
    }

    internal void RecordWindowChange(WindowChange change)
    {
        // Called by the WinEvent subscriber: enqueue only. No catalog, COM, placement or file work here.
        if (change.Kind is WindowChangeKind.MoveStarted or WindowChangeKind.MoveEnded && nativeDragEvents.Count < 32)
            nativeDragEvents.Enqueue(change);
        if (change.Kind != WindowChangeKind.Destroyed || change.Handle == 0) return;
        if (admissionDestroyedHints.Count >= 2048) { admissionIdentityGap = true; return; }
        admissionDestroyedHints.Add(change.Handle);
    }

    private void ResetAutomaticAdmission(WindowCatalogSnapshot snapshot)
    { admissionTracker.Reset(snapshot, includeExisting: true); admissionDestroyedHints.Clear(); admissionIdentityGap = false; }

    private void DrainAdmissionHints(WindowCatalogSnapshot snapshot)
    {
        if (admissionIdentityGap) { ResetAutomaticAdmission(snapshot); return; }
        var destroyed = admissionDestroyedHints.ToArray(); admissionDestroyedHints.Clear();
        foreach (var handle in destroyed) admissionTracker.ForgetDestroyed(handle);
    }

    internal void ToggleCandidate(Guid id, bool @checked)
    {
        var model = candidateModels.FirstOrDefault(item => item.Id == id);
        if (model is null) return;
        selectedCandidateId = id;
        if (model.Managed && session?.IsRunning == true) checkedCandidateIds.Add(id);
        else if (!model.Supported) checkedCandidateIds.Remove(id);
        else if (@checked) checkedCandidateIds.Add(id);
        else checkedCandidateIds.Remove(id);
        if (@checked && session?.IsRunning == true && model is { Supported: true, Managed: false })
            AddSelectedWindows();
        else
        {
            if (lastSnapshot is not null) RenderCandidates(lastSnapshot);
            UpdateAdmissionState();
            StatusChanged?.Invoke();
        }
    }

    internal void SelectCandidate(Guid? id)
    {
        selectedCandidateId = id;
        if (id is { } target && session?.IsRunning == true)
            Act(() => session.Focus(target, DateTimeOffset.UtcNow));
        else if (lastSnapshot is not null)
        {
            RenderCandidates(lastSnapshot);
            StatusChanged?.Invoke();
        }
    }

    private void RenderCandidates(WindowCatalogSnapshot snapshot)
    {
        if (layout is null) return;
        var running = session?.IsRunning == true;
        var managedIds = session?.ManagedIds.ToHashSet() ?? [];
        var activeId = session?.ActiveWindowId;
        var next = snapshot.Entries.Where(entry => entry.Admission.IsAdmitted && entry.Id is not null).Select(entry =>
        {
            var reason = ManagedCanvasSession.Unsupported(entry, layout); var id = entry.Id!.Value;
            var owned = running && managedIds.Contains(id);
            var pinned = entry.Observation.Identity is { } identity && fixedWindows.Contains(identity);
            var denied = entry.Observation.Identity is { } current && session?.SkippedUnavailable.Contains(current) == true;
            var prefix = pinned ? "便签 · " : owned ? "画布 · " : denied ? "权限不足 · " : reason is null ? "待接入 · " : "暂不可用 · ";
            var check = owned || checkedCandidateIds.Contains(id) && reason is null && !pinned && !denied;
            return (Model: new Candidate(id, prefix + entry.Observation.Title + (reason is null ? "" : " · " + reason), reason is null && !pinned && !denied, owned),
                View: new TerminalCandidateEntry(id, prefix + entry.Observation.Title + (reason is null ? "" : " · " + reason), check, pinned, id == activeId || id == selectedCandidateId));
        }).ToArray();

        candidateModels = next.Select(x => x.Model).ToArray();
        candidateEntries = next.Select(x => x.View).ToArray();
        checkedCandidateIds.RemoveWhere(id => candidateModels.All(m => m.Id != id));
    }

    private void UpdateAdmissionState()
    {
        if (WorkspaceRestoring) { admissionTimer.Stop(); return; }
        if (!automaticAdmissionChecked || session?.IsRunning != true || layout is null || lastSnapshot is null)
        { admissionTimer.Stop(); return; }
        admissionTracker.Observe(lastSnapshot, session.ManagedIds.ToHashSet(), layout, DateTimeOffset.UtcNow, AutomaticExclusions);
        if (admissionTracker.PendingHandles.Count > 0) admissionTimer.Start(); else admissionTimer.Stop();
    }

    private void AddSelectedWindows()
    {
        if (session?.IsRunning != true || reading || session.IsBusy || session.HasPending || overview is not null) return;
        var ids = candidateModels.Where(item => !item.Managed && item.Supported && checkedCandidateIds.Contains(item.Id)).Select(item => item.Id).ToHashSet();
        if (ids.Count == 0) return;
        try
        {
            EndNavigationForEditing(); reading = true; lastSnapshot = catalog.Inspect(); DrainAdmissionHints(lastSnapshot);
            if (IsDisposed || Disposing) return;
            session.Observe(lastSnapshot, BorderlessFlatWindow.Windows.WindowEventListener.ForegroundWindow, DateTimeOffset.UtcNow);
            if (!session.IsRunning) { notice = session.Message; return; }
            var selection = lastSnapshot.Entries.Where(entry => entry.Id is { } id && ids.Contains(id)).ToArray();
            if (selection.Length != ids.Count) { notice = "新窗口已经关闭或身份改变，请重新选择。"; return; }
            session.AddWindows(selection, DateTimeOffset.UtcNow, preservePhysicalPosition: PreserveNewWindowPlacement(session)); notice = null;
        }
        catch (Exception exception) when (Expected(exception)) { session.Pause($"接入异常，已暂停恢复：{exception.Message}"); notice = session.Message; }
        finally { reading = false; if (!IsDisposed && !Disposing) RefreshState(); }
    }

    private void AddAutomaticWindows()
    {
        if (WorkspaceRestoring) { admissionTimer.Stop(); return; }
        if (!automaticAdmissionChecked || session?.IsRunning != true) { admissionTimer.Stop(); return; }
        if (reading || editingSettings || desktopTransitionPending || session.IsBusy || session.HasPending || session.HasNativeDrag
            || session.HasExplicitThrow || session.HasPageTransition || OperationSelectionActive || overview is not null || openingOverview
            || gestures?.HasGesture == true || navigationState is { Crosshair: true }) return;
        admissionTimer.Stop();
        try
        {
            reading = true;
            foreach (var handle in admissionTracker.PendingHandles) catalog.RefreshWindow(handle);
            lastSnapshot = catalog.Current;
            DrainAdmissionHints(lastSnapshot);
            if (IsDisposed || Disposing || !automaticAdmissionChecked) return;
            session.Observe(lastSnapshot, BorderlessFlatWindow.Windows.WindowEventListener.ForegroundWindow, DateTimeOffset.UtcNow);
            if (!session.IsRunning || layout is null) return;
            var now = DateTimeOffset.UtcNow;
            UpdateFixedLaunches(lastSnapshot);
            admissionTracker.Observe(lastSnapshot, session.ManagedIds.ToHashSet(), layout, now, AutomaticExclusions);
            var ready = admissionTracker.Ready(now);
            if (ready.Count > 0 && session.AddWindows(ready, now, preservePhysicalPosition: PreserveNewWindowPlacement(session), skipUnavailable: true))
                notice = null;
        }
        catch (Exception exception) when (Expected(exception)) { session.Pause($"自动接入异常，已暂停恢复：{exception.Message}"); notice = session.Message; }
        finally { reading = false; if (!IsDisposed && !Disposing) RefreshState(); }
    }
}
